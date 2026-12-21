using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Cikis yollari: oyuncudan alanin her cikis kapisina giden yol, her biri ayri renkte,
///     kapinin yaninda gittigi yerin adiyla.
///
///     Cikislar iki kaynaktan (TileExits): zemin karolari alan yuklenir yuklenmez butun
///     cikislari veriyor, uzaktakiler dahil; kapi varliklari yaklasinca yukleniyor ve
///     karo tahmininin yerine kesin konumu veriyor. Karolar alan basina bir kez okunuyor,
///     varliklar bes saniyede bir.
///
///     Her cikisa bir kez mesafe haritasi (FlowField) hesaplaniyor, konumu degisirse
///     (varlik yuklenip karo tahminini duzelttiginde) yeniden. Kapi sayisi degisirse
///     maliyet izgarasi ve butun haritalar yeniden hesaplaniyor.
///
///     Cizimde yol her karede mesafe haritasindan cikariliyor - oyuncu yuruyunce yeniden
///     arama yok. Kapiya varmis sayilacak kadar yakinsan o kapinin yolu cizilmiyor.
/// </summary>
internal sealed partial class OverlayForm
{
    private const int ExitRefreshMs = 1000;
    private const float PathWidth = 3f;
    private const float ReachedCells = 14f;

    /// <summary>
    ///     Cikis renkleri, bulunma sirasina gore. Canavar renkleriyle (kirmizi, mavi, sari,
    ///     kahverengi) karismayacak sekilde secildi.
    /// </summary>
    private static readonly Color[] ExitColors =
    {
        Color.FromArgb(0, 235, 235),     // camgobegi
        Color.FromArgb(235, 70, 235),    // eflatun
        Color.FromArgb(120, 255, 60),    // yesil
        Color.FromArgb(255, 150, 30),    // turuncu
        Color.FromArgb(245, 245, 245),   // beyaz
        Color.FromArgb(255, 130, 190),   // pembe
    };

    private static readonly Font ExitLabelFont = new("Segoe UI", 9f, FontStyle.Bold);
    private static readonly SolidBrush LabelShadow = new(Color.FromArgb(20, 20, 20));

    private (float X, float Y)? enteredAt;
    private readonly Dictionary<uint, ExitFinder.Exit> seenDoors = new();

    /// <summary>
    ///     The game unloads a door once the player has walked off, and its path vanished with it. Area transitions
    ///     seen in this area are therefore kept. Other exits, such as portals, come and go and are not.
    /// </summary>
    private List<ExitFinder.Exit> Remember(List<ExitFinder.Exit> loaded)
    {
        foreach (var door in loaded.Where(e => e.Lasting)) { this.seenDoors[door.Id] = door; }
        return loaded.Where(e => !e.Lasting).Concat(this.seenDoors.Values).ToList();
    }

    private sealed class PathTarget
    {
        internal required TileExits.Target Exit;
        internal required FlowField Field;
        internal required Pen Pen;
        internal required SolidBrush Brush;
        internal int LastCell = -1;
        internal PointF[] LastPoints = Array.Empty<PointF>();

        /// <summary>The route kept for the ground line, in map cells.</summary>
        internal PointF[] Ground = Array.Empty<PointF>();
    }

    private readonly Dictionary<(uint, ulong), EntityReader.EntityInfo?> exitCache = new();
    private readonly Dictionary<string, Color> exitColors = new(StringComparer.Ordinal);
    private System.Threading.Timer? pathTimer;
    private PathTarget[] pathTargets = Array.Empty<PathTarget>();
    private List<TileExits.Target>? tileTargets;
    private int tileListGeneration;
    private int tileAreaGeneration;
    private ulong pathArea;
    private byte[]? costGrid;
    private int costWidth;
    private int costHeight;
    private int doorCount = -1;
    private int pathRefreshing;

    /// <summary>SetArea'dan cagriliyor; zamanlayiciyi bir kez kurar.</summary>
    private void StartPathTracking()
    {
        if (this.pathTimer is not null) { return; }

        this.pathTimer = new System.Threading.Timer(_ => this.RefreshExits(), null, 500, ExitRefreshMs);
        this.Disposed += (_, _) => this.pathTimer?.Dispose();
    }

    private void RefreshExits()
    {
        if (Interlocked.Exchange(ref this.pathRefreshing, 1) == 1) { return; }

        try
        {
            var h = this.handle;
            var area = this.areaBase;
            var raw = this.raw;
            var bytesPerRow = this.rawBytesPerRow;
            var gridX = this.gridWidth;
            var gridY = this.gridHeight;

            if (h == IntPtr.Zero || area == 0 || raw is null || gridX <= 0 || gridY <= 0)
            {
                this.pathTargets = Array.Empty<PathTarget>();
                return;
            }

            if (area != this.pathArea)
            {
                this.exitCache.Clear();
                this.exitColors.Clear();
                this.pathTargets = Array.Empty<PathTarget>();
                this.tileTargets = null;
                this.costGrid = null;
                this.doorCount = -1;
                this.pathArea = area;
                this.enteredAt = null;
                this.seenDoors.Clear();
            }

            // Cikis listesi yeni indirildiyse (ExitListFeed) ya da oyunun gunlugu yeni bir alan kimligi
            // yazdiysa (GameLog) bu alanin karolari yeniden eslensin. Kimlik satiri alan yuklenirken
            // yaziliyor; alan ondan once gorulduyse bir sonraki turda dogru kimlikle yeniden eslenir.
            GameLog.Poll(h);
            if (this.tileListGeneration != TileExits.ListGeneration || this.tileAreaGeneration != GameLog.Generation)
            {
                this.tileTargets = null;
                this.tileListGeneration = TileExits.ListGeneration;
                this.tileAreaGeneration = GameLog.Generation;
            }

            // Karolar statik: alan basina bir kez.
            this.tileTargets ??= TileExits.FromTiles(
                TileReader.Read(h, area + AreaLayout.Terrain, gridX / TileReader.CellsPerTile, gridY / TileReader.CellsPerTile),
                GameLog.AreaId);

            // Where this area was first seen from: the entrance, unless the radar was started part way through.
            if (this.enteredAt is null && this.Player is { } here) { this.enteredAt = (here.X, here.Y); }
            if (this.enteredAt is { } entry) { this.tileTargets = TileExits.OneSignpost(this.tileTargets, entry.X, entry.Y); }

            var doors = new List<(float X, float Y)>();
            var entities = this.Remember(ExitFinder.Find(h, area, this.exitCache, doors));
            var candidates = TileExits.WithEntities(this.tileTargets, entities);
            var exits = TileExits.Drawable(candidates).Select(this.FollowBoss).ToList();
            this.LogExits(candidates, exits.Count);
            this.seenExitNames = exits.Select(x => x.Name).Distinct().ToArray();

            var rebuildAll = false;
            if (this.costGrid is null || doors.Count != this.doorCount)
            {
                this.costGrid = FlowField.BuildCostGrid(raw, bytesPerRow, gridX, gridY, doors, out this.costWidth, out this.costHeight);
                this.doorCount = doors.Count;
                rebuildAll = true;
            }

            var previous = this.pathTargets;
            var next = new List<PathTarget>(exits.Count);

            foreach (var exit in exits)
            {
                // Renk anahtara bagli: yeni bir cikis eklenince eskilerin rengi degismesin.
                if (!this.exitColors.TryGetValue(exit.Key, out var color))
                {
                    color = ExitColors[this.exitColors.Count % ExitColors.Length];
                    this.exitColors[exit.Key] = color;
                }

                var reuse = rebuildAll
                    ? null
                    : previous.FirstOrDefault(t => t.Exit.Key == exit.Key && t.Exit.X == exit.X && t.Exit.Y == exit.Y);

                next.Add(reuse ?? new PathTarget
                {
                    Exit = exit,
                    Field = FlowField.Build(this.costGrid, this.costWidth, this.costHeight, exit.X, exit.Y),
                    Pen = new Pen(color, PathWidth) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round },
                    Brush = new SolidBrush(color),
                });
            }

            // Hesap surerken alan degistiyse sonucu yazma.
            if (area == this.areaBase) { this.pathTargets = next.ToArray(); }
        }
        catch (Exception ex)
        {
            CrashLog.Write("cikis yollari", ex);
        }
        finally
        {
            Interlocked.Exchange(ref this.pathRefreshing, 0);
        }
    }

    private HashSet<string> hiddenPaths = new(StringComparer.OrdinalIgnoreCase);
    private volatile string[] seenExitNames = Array.Empty<string>();

    /// <summary>Bu alanda cizilebilir cikislarin adlari.</summary>
    internal string[] SeenExitNames => this.seenExitNames;

    /// <summary>Adi bu kumede olan cikis hic cizilmiyor (yol, isaret, ad).</summary>
    internal void SetHiddenPaths(IEnumerable<string> names)
    {
        this.hiddenPaths = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        this.Invalidate();
    }

    private string lastExitLog = "";

    /// <summary>
    ///     Cikis listesi degisince tek satir: kac cikis cizilir, kac tahmin elendi, adlari ve oyuncuya
    ///     uzakliklari, ve Radar listesinin yuklenip yuklenmedigi (liste 0 = yok). "Su cikisa neden yol
    ///     cizilmiyor" sorusu ekran goruntusu olmadan buradan cevaplaniyor.
    /// </summary>
    private void LogExits(List<TileExits.Target> candidates, int drawn)
    {
        var key = string.Join("|", candidates.Select(t => $"{t.Name}@{t.X:F0},{t.Y:F0}{(t.Generic ? "!" : "")}"));
        if (key == this.lastExitLog) { return; }
        this.lastExitLog = key;

        var player = this.Player;
        string Far(TileExits.Target t) => player is { } p
            ? $" {Math.Sqrt(((t.X - p.X) * (t.X - p.X)) + ((t.Y - p.Y) * (t.Y - p.Y))):F0}"
            : "";

        CrashLog.Write($"cikislar: {drawn} cizilir, {candidates.Count - drawn} elendi, liste {TileExits.RadarListCount}, alan {GameLog.AreaId ?? "?"}  " +
                       string.Join("; ", candidates.Select(t => $"{(t.Generic ? "ELENDI " : "")}{t.Name}{Far(t)}")), null);
    }

    /// <summary>How far from its arena a unique monster is still taken to be that arena's boss (world units).</summary>
    private const float BossRange = 2500f;

    /// <summary>
    ///     A boss target moved onto the boss once the game has it loaded: the nearest unique monster to the arena.
    ///     Rounded, so that its small movements do not rebuild the route every time.
    /// </summary>
    private TileExits.Target FollowBoss(TileExits.Target target)
    {
        if (!target.Boss) { return target; }

        var best = BossRange * BossRange;
        var found = target;
        var bytes = new byte[8];
        foreach (var (render, rarity) in this.trackedMonsters)
        {
            if (rarity != 3 || !EntityReader.Read(this.handle, render + EntityReader.RenderPosition, bytes)) { continue; }

            var x = BitConverter.ToSingle(bytes, 0);
            var y = BitConverter.ToSingle(bytes, 4);
            var off = ((x - target.X) * (x - target.X)) + ((y - target.Y) * (y - target.Y));
            if (x > 0 && y > 0 && off < best) { (best, found) = (off, target with { X = MathF.Round(x / 100) * 100, Y = MathF.Round(y / 100) * 100 }); }
        }

        return found;
    }

    /// <summary>With the game's map closed: draw the routes to exits and bosses on the ground, in the game view.</summary>
    internal bool GroundPaths;

    private const float GroundStepCells = 4f;

    private bool ShowGroundPaths => this.GroundPaths && !this.userHidden && !this.panelCovers && !GameLog.Loading && this.pathTargets.Length > 0;

    /// <summary>
    ///     The routes seen through the game's camera. The ground is taken to be level with the player, so on slopes
    ///     and stairs a line sits a little above or below the floor.
    /// </summary>
    private bool PaintGroundPaths(Graphics g, PlayerPos player)
    {
        if (!this.ShowGroundPaths || this.handle == IntPtr.Zero || this.Camera(player) is not { } camera) { return false; }

        var client = this.ClientSize;
        var k = client.Height / 1080f;
        var reach = RectangleF.FromLTRB(34 * k, 34 * k, client.Width - (34 * k), client.Height - (40 * k));
        var here = new PointF((player.X / PlayerPos.UnitsPerCell) + this.MapOffsetX, (player.Y / PlayerPos.UnitsPerCell) + this.MapOffsetY);
        var line = new List<PointF>(256);
        var drew = false;

        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var (lifeCorner, skillCorner) = HudCorners(client);
        g.ExcludeClip(Rectangle.Round(lifeCorner));
        g.ExcludeClip(Rectangle.Round(skillCorner));

        foreach (var target in this.pathTargets)
        {
            if (this.hiddenPaths.Contains(target.Exit.Name) || Unnamed(target.Exit.Name)) { continue; }

            var ex = (target.Exit.X - player.X) / PlayerPos.UnitsPerCell;
            var ey = (target.Exit.Y - player.Y) / PlayerPos.UnitsPerCell;
            if ((ex * ex) + (ey * ey) < ReachedCells * ReachedCells) { continue; }

            var (route, passed) = this.GroundRoute(target, player, here);
            line.Clear();

            // Begins a little way ahead: nothing moves around the character's feet.
            for (var i = passed + GroundLead; i < route.Length; i++)
            {
                var x = (route[i].X - this.MapOffsetX) * PlayerPos.UnitsPerCell;
                var y = (route[i].Y - this.MapOffsetY) * PlayerPos.UnitsPerCell;

                // Once the route reaches the screen's edge or the interface, that is where it ends.
                if (Project(camera, x, y, player.Z, client) is not { } at || !reach.Contains(at) ||
                    lifeCorner.Contains(at) || skillCorner.Contains(at))
                {
                    break;
                }

                line.Add(at);
            }

            if (line.Count < 2) { continue; }

            var points = line.ToArray();
            this.lineEnds[target.Exit.Key] = points[^1]; // the edge marker goes where the line does
            using var pen = new Pen(this.Faded(target.Pen.Color, Mark.Paths), 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

            // One dash per stretch of the kept route, so the dashes lie still on the ground instead of crawling.
            for (var i = 1; i < points.Length; i++)
            {
                var (a, b) = (points[i - 1], points[i]);
                g.DrawLine(pen, a, new PointF(a.X + ((b.X - a.X) * 0.6f), a.Y + ((b.Y - a.Y) * 0.6f)));
                this.Touch(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
            }

            drew = true;
        }

        g.Restore(saved);
        return drew;
    }

    /// <summary>Where each ground line ends on screen this frame, by target.</summary>
    private readonly Dictionary<string, PointF> lineEnds = new();

    /// <summary>A door whose destination could not be read: it still shows on the map, without a line or edge marker.</summary>
    private static bool Unnamed(string name) => name.StartsWith("AreaTransition", StringComparison.Ordinal);

    private const int GroundLead = 3;       // route points (about 12 cells) left out in front of the player
    private const float GroundStray = 25f;  // cells from the kept route before a new one is worked out

    /// <summary>
    ///     The route drawn on the ground, and how far along it the player is. It is worked out once and then left
    ///     where it is, so the line does not keep changing shape; a new one only when the player has left it.
    /// </summary>
    private (PointF[] Route, int Passed) GroundRoute(PathTarget target, PlayerPos player, PointF here)
    {
        var route = target.Ground;
        var nearest = 0;
        var best = float.MaxValue;
        for (var i = 0; i < route.Length; i++)
        {
            var d = Gap(route[i], here);
            if (d < best) { (best, nearest) = (d, i); }
        }

        if (best <= GroundStray) { return (route, nearest); }

        var path = target.Field.PathFrom(player.X, player.Y);
        if (path.Count == 0) { return (Array.Empty<PointF>(), 0); }
        path.Add(new PointF(target.Exit.X / PlayerPos.UnitsPerCell, target.Exit.Y / PlayerPos.UnitsPerCell));

        // The route's own straight stretches, cut into equal pieces: each piece becomes one dash.
        var corners = new List<PointF> { here };
        corners.AddRange(path.Select(q => new PointF(q.X + this.MapOffsetX, q.Y + this.MapOffsetY)));

        var dashes = new List<PointF> { here };
        var carried = 0f;
        for (var i = 1; i < corners.Count; i++)
        {
            var (a, b) = (corners[i - 1], corners[i]);
            var length = Gap(a, b);
            var at = GroundStepCells - carried;
            for (; at <= length; at += GroundStepCells)
            {
                dashes.Add(new PointF(a.X + ((b.X - a.X) * at / length), a.Y + ((b.Y - a.Y) * at / length)));
            }

            carried = length - (at - GroundStepCells);
        }

        dashes.Add(corners[^1]);
        target.Ground = dashes.ToArray();
        return (target.Ground, 0);

        static float Gap(PointF a, PointF b) => MathF.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
    }

    private static int CoarseCell(PlayerPos player) =>
        ((int)(player.Y / PlayerPos.UnitsPerCell) / FlowField.Factor * 100000) + ((int)(player.X / PlayerPos.UnitsPerCell) / FlowField.Factor);

    /// <summary>Refreshes the route to an exit; unchanged while the player stays in the same coarse cell.</summary>
    private void UpdatePath(PathTarget target, PlayerPos player, int playerCell)
    {
        // Oyuncu kaba hucre degistirmediyse yol ayni; mesafe haritasini yeniden yurume.
        if (target.LastCell != playerCell)
        {
            var path = target.Field.PathFrom(player.X, player.Y);

            // Mesafe haritasi kapinin cevresini hedef sayiyor (kapi cogu zaman duvarin
            // icinde); yol bu yuzden kapidan ~18 hucre once bitiyordu. Son parcayi
            // kapinin kendisine duz cizgiyle bagliyoruz.
            if (path.Count > 0)
            {
                path.Add(new PointF(target.Exit.X / PlayerPos.UnitsPerCell, target.Exit.Y / PlayerPos.UnitsPerCell));
            }

            target.LastPoints = path.Select(q => new PointF(q.X + this.MapOffsetX, q.Y + this.MapOffsetY)).ToArray();
            target.LastCell = playerCell;
        }
    }

    /// <summary>Oyuncudan her cikisa yol, cikisin yerine bir isaret ve ad. PaintOverlay'den cagriliyor.</summary>
    private void PaintPaths(Graphics g, Matrix transform, PlayerPos player)
    {
        var targets = this.pathTargets;
        if (targets.Length == 0) { return; }

        using var outline = new Pen(this.Faded(MonsterOutline.Color, Mark.ExitIcons), 1f);
        using var shadow = new SolidBrush(this.Faded(LabelShadow.Color, Mark.ExitIcons));
        var saved = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;

        var playerCell = CoarseCell(player);

        foreach (var target in targets)
        {
            if (this.hiddenPaths.Contains(target.Exit.Name)) { continue; }

            using var pen = (Pen)target.Pen.Clone();
            pen.Color = this.Faded(pen.Color, Mark.Paths);
            using var brush = new SolidBrush(this.Faded(target.Brush.Color, Mark.ExitIcons));

            var ex = (target.Exit.X - player.X) / PlayerPos.UnitsPerCell;
            var ey = (target.Exit.Y - player.Y) / PlayerPos.UnitsPerCell;
            var reached = (ex * ex) + (ey * ey) < ReachedCells * ReachedCells;

            if (!reached)
            {
                this.UpdatePath(target, player, playerCell);

                if (target.LastPoints.Length >= 2)
                {
                    var points = (PointF[])target.LastPoints.Clone();
                    transform.TransformPoints(points);
                    g.DrawLines(pen, points);
                    for (var i = 1; i < points.Length; i++)
                    {
                        var (a, b) = (points[i - 1], points[i]);
                        this.Touch(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
                    }
                }
            }

            // Cikisin yeri: kucuk dolu kare ve gittigi yer. Yol cizilmese de gorunsun.
            var marker = new[]
            {
                new PointF((target.Exit.X / PlayerPos.UnitsPerCell) + this.MapOffsetX,
                           (target.Exit.Y / PlayerPos.UnitsPerCell) + this.MapOffsetY),
            };
            transform.TransformPoints(marker);
            var m = marker[0];

            var nameSize = g.MeasureString(target.Exit.Name, ExitLabelFont);
            this.Touch(m.X - 7, m.Y - 9, 18 + nameSize.Width, Math.Max(16, nameSize.Height + 2));
            g.FillRectangle(brush, m.X - 6, m.Y - 6, 12, 12);
            g.DrawRectangle(outline, m.X - 6, m.Y - 6, 12, 12);

            // Saydamlik anahtari saf siyah; golge 20'lik gri, yazi okunakli kalsin. Kenar
            // yumusatmasi siyaha karisip bulanik hale getirdigi icin tek bit yazi.
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
            g.DrawString(target.Exit.Name, ExitLabelFont, shadow, m.X + 10, m.Y - 7);
            g.DrawString(target.Exit.Name, ExitLabelFont, brush, m.X + 9, m.Y - 8);
        }

        g.SmoothingMode = saved;
    }
}
