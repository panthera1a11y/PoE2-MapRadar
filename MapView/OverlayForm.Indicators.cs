using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Edge indicators: a small orb for each tracked thing, with its name and distance in grid cells. While the thing
///     is off screen the orb sits on the screen edge, on the side it lies on as seen from the player; once it is on
///     screen there is no orb, only the name and a small arrow just above the thing itself. Drawn whether the game's map
///     is open or not. Tracked: exits/transitions (not the ones hidden in Paths), the mechanics enabled in
///     Mechanics, and unique monsters.
/// </summary>
internal sealed partial class OverlayForm
{
    internal bool EdgeIndicators = true;

    /// <summary>Also a marker over a thing that is on screen.</summary>
    internal bool MarkersOnScreen = true;

    /// <summary>Without the camera: closer than this (grid cells) the thing is taken to be on screen and gets no orb.</summary>
    private const float IndicatorMinCells = 55f;

    /// <summary>The player has arrived: no orb at all.</summary>
    private const float IndicatorArrivedCells = 12f;

    private const float OrbRadius = 13f;

    private static readonly Font OrbFont = new("Segoe UI", 10f, FontStyle.Bold);
    private static readonly Font OrbLabelFont = new("Segoe UI", 8.25f, FontStyle.Bold);

    /// <summary>One thing to point at. Direction is in screen space, Cells the distance, At the thing if it is on screen.</summary>
    private readonly record struct Indicator(PointF Direction, float Cells, Color Colour, string Name, long Key, PointF? At = null);

    private PointF? indicatorOrigin;

    private List<Indicator> CollectIndicators(PlayerPos player)
    {
        var list = new List<Indicator>();
        var h = this.handle;
        if (!this.EdgeIndicators || h == IntPtr.Zero) { return list; }

        // The world view is a tilted perspective camera, so the map's flat angle points a little off. With the camera
        // (the one the health bars use) the direction is where the line to the target really runs on screen. Without
        // it, the map's angle.
        var client = this.ClientSize;
        var camera = this.Camera(player);
        var from = camera is null ? null : Project(camera, player.X, player.Y, player.Z, client);
        this.indicatorOrigin = from;
        var angle = 38.7 * Math.PI / 180;
        float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle) * (this.FlipY ? -1f : 1f);

        var k = client.Height / 1080f;
        var view = RectangleF.FromLTRB(34 * k, 34 * k, client.Width - (34 * k), client.Height - (40 * k));
        var (lifeCorner, skillCorner) = HudCorners(client);

        // z: the thing's own height where it is known, else the ground the player stands on.
        // markNear: whether it is still marked once it can be seen (not what the game names itself: people, doors, portals).
        void Add(long key, float x, float y, Color colour, string name, PointF? lineEnd = null, float? z = null, bool markNear = true)
        {
            var dx = (x - player.X) / PlayerPos.UnitsPerCell;
            var dy = (y - player.Y) / PlayerPos.UnitsPerCell;
            var cells = MathF.Sqrt((dx * dx) + (dy * dy));
            if (!float.IsFinite(cells) || cells < (from is null ? IndicatorMinCells : IndicatorArrivedCells)) { return; }
            var direction = new PointF((dx - dy) * cos, -(dx + dy) * sin);
            var height = z is { } own && float.IsFinite(own) ? own : player.Z;
            if (from is not null && Project(camera!, x, y, height, client) is { } seen &&
                view.Contains(seen) && !lifeCorner.Contains(seen) && !skillCorner.Contains(seen))
            {
                if (markNear && this.MarkersOnScreen) { list.Add(new Indicator(direction, cells, colour, name, key, seen)); }
                return;
            }

            // A point part of the way there: the same line on screen, and never behind the camera.
            var part = Math.Min(1f, 30f / cells);
            if (from is { } origin &&
                Project(camera!, player.X + ((x - player.X) * part), player.Y + ((y - player.Y) * part),
                    player.Z + ((height - player.Z) * part), client) is { } to)
            {
                direction = new PointF(to.X - origin.X, to.Y - origin.Y);
            }

            // With a line on the ground to it, the marker belongs at the end of that line, not on the straight bearing.
            if (lineEnd is { } end && from is { } start) { direction = new PointF(end.X - start.X, end.Y - start.Y); }

            list.Add(new Indicator(direction, cells, colour, name, key));
        }

        foreach (var target in this.pathTargets)
        {
            if (this.hiddenPaths.Contains(target.Exit.Name) || Unnamed(target.Exit.Name)) { continue; }
            Add(HashCode.Combine(1, target.Exit.Key), target.Exit.X, target.Exit.Y, target.Brush.Color, target.Exit.Name,
                this.lineEnds.TryGetValue(target.Exit.Key, out var end) ? end : null,
                markNear: target.Exit.Boss);
        }

        static bool GameNames(string id) => id is "NPC" or "Entrance" or "Portal" or "Waypoint";

        var buffer = new byte[12];
        bool Position(ulong render, out float x, out float y, out float z)
        {
            x = y = z = 0;
            if (!EntityReader.Read(h, render + EntityReader.RenderPosition, buffer)) { return false; }
            x = BitConverter.ToSingle(buffer, 0);
            y = BitConverter.ToSingle(buffer, 4);
            z = BitConverter.ToSingle(buffer, 8);
            return float.IsFinite(x) && float.IsFinite(y) && x > 0 && y > 0;
        }

        static Color MechanicColour(string id)
        {
            var rgb = MechanicIcons.Rgb(id);
            return Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        }

        foreach (var (render, id, label) in this.mechanics)
        {
            if (Position(render, out var x, out var y, out var z)) { Add((long)render, x, y, MechanicColour(id), label, z: z, markNear: !GameNames(id)); }
        }

        foreach (var (x, y, id, label) in this.mechanicSpots) { Add(HashCode.Combine(2, x, y), x, y, MechanicColour(id), label, markNear: !GameNames(id)); }

        const int Unique = 3;
        if (this.icons.Visible[Unique])
        {
            foreach (var monster in this.trackedMonsters)
            {
                // not a second orb for the boss the "Boss" one already points at
                if (monster.Rarity == Unique && Position(monster.Render, out var x, out var y, out var z) &&
                    !this.pathTargets.Any(t => t.Exit.Boss && !this.hiddenPaths.Contains(t.Exit.Name) &&
                                               Math.Abs(t.Exit.X - x) < 400 && Math.Abs(t.Exit.Y - y) < 400))
                {
                    Add((long)monster.Render, x, y, RarityColor(Unique), "Unique", z: z, markNear: false); // it has its health bar
                }
            }
        }

        return list;
    }

    private bool PaintIndicators(Graphics g, PlayerPos player)
    {
        var list = this.CollectIndicators(player);
        if (list.Count == 0) { return false; }

        DrawIndicators(g, this.ClientSize, this.indicatorOrigin, list, this.MarkOpacity[(int)Mark.Edge], this.Touch, this.orbMemory);
        return true;
    }

    /// <summary>The parts of the screen the game's own interface fills: life and flasks, mana and skills.</summary>
    private static (RectangleF Life, RectangleF Skills) HudCorners(Size client)
    {
        var k = client.Height / 1080f;
        var top = client.Height - (215 * k);
        return (new RectangleF(0, top, 610 * k, 215 * k), new RectangleF(client.Width - (570 * k), top, 570 * k, 215 * k));
    }

    private static void DrawIndicators(Graphics g, Size client, PointF? origin, List<Indicator> list, int opacity, Action<RectangleF> touch, OrbMemory memory)
    {
        Color Faded(Color c) => Color.FromArgb(Math.Clamp(255 * opacity / 100, 0, 255), c);
        var k = client.Height / 1080f;
        var top = 34 * k;
        // the rays start at the character, which the camera shows a little above the middle
        var centre = origin ?? new PointF(client.Width / 2f, client.Height / 2f);

        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Default;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;

        // Black is the transparency key, so the darkest colour used is (20, 20, 20).
        using var dark = new SolidBrush(Faded(Color.FromArgb(20, 20, 20)));
        using var rim = new Pen(Faded(Color.FromArgb(20, 20, 20)), 2f);
        using var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        // On screen: the name above the thing and a small arrow pointing down at it, stacked upwards if crowded.
        var taken = new List<RectangleF>();
        foreach (var item in list.Where(i => i.At is not null).OrderBy(i => i.Key))
        {
            var at = item.At!.Value;
            var size = g.MeasureString(item.Name, OrbLabelFont);
            RectangleF Label(PointF p) => new(p.X - (size.Width / 2), p.Y - 5 - size.Height, size.Width, size.Height);

            var spot = new PointF(at.X, Math.Max(top, at.Y - (30 * k)));
            var place = spot;
            for (var step = 1; step <= 40 && taken.Any(r => r.IntersectsWith(Label(place))); step++)
            {
                place = new PointF(spot.X, spot.Y - (step * 16f));
            }

            var name = Label(place);
            taken.Add(name);

            using var fill = new SolidBrush(Faded(item.Colour));
            var arrow = new[] { new PointF(place.X - 6, place.Y - 3), new PointF(place.X + 6, place.Y - 3), new PointF(place.X, place.Y + 7) };
            g.FillPolygon(fill, arrow);
            g.DrawPolygon(rim, arrow);
            touch(name);
            touch(RectangleF.Inflate(new RectangleF(place.X - 6, place.Y - 3, 12, 10), 4, 4));
            g.FillRectangle(dark, name);
            g.DrawString(item.Name, OrbLabelFont, fill, name.Location);
        }

        // Off screen: an orb on the track round the edge.
        var track = new Track(client);
        var orbs = new List<Orb>();
        foreach (var item in list.Where(i => i.At is null))
        {
            // room for a distance of four figures, so the text changing does not move anything
            var size = g.MeasureString($"{item.Name} ×9  0000", OrbLabelFont);
            orbs.Add(new Orb
            {
                Key = item.Key,
                Name = item.Name,
                Cells = item.Cells,
                Colour = item.Colour,
                Target = track.Toward(centre, item.Direction.X, item.Direction.Y),
                Wide = Math.Max(size.Width, 2 * OrbRadius) + 6,
                Tall = Math.Max(size.Height, 2 * OrbRadius) + 6,
            });
        }

        foreach (var item in ArrangeOrbs(track, orbs, memory))
        {
            var (place, inward) = track.Point(item.At);
            var text = item.Count > 1 ? $"{item.Name} \u00d7{item.Count}  {item.Cells:F0}" : $"{item.Name}  {item.Cells:F0}";
            var size = g.MeasureString(text, OrbLabelFont);

            // The label sits on the inner side of the orb.
            var label = inward.X != 0
                ? new RectangleF(inward.X < 0 ? place.X - OrbRadius - 4 - size.Width : place.X + OrbRadius + 4, place.Y - (size.Height / 2), size.Width, size.Height)
                : new RectangleF(
                    Math.Clamp(place.X - (size.Width / 2), 2, Math.Max(2, client.Width - size.Width - 2)),
                    inward.Y < 0 ? place.Y - OrbRadius - 4 - size.Height : place.Y + OrbRadius + 4,
                    size.Width,
                    size.Height);

            using var fill = new SolidBrush(Faded(item.Colour));

            // Pointer towards the thing, from wherever the orb has had to move to.
            var (dx, dy) = track.Point(item.Target).Spot is var aim ? (aim.X - centre.X, aim.Y - centre.Y) : (0f, 1f);
            var length = Math.Max(1f, MathF.Sqrt((dx * dx) + (dy * dy)));
            float ux = dx / length, uy = dy / length;
            var pointer = new[]
            {
                new PointF(place.X + (ux * (OrbRadius + 10)), place.Y + (uy * (OrbRadius + 10))),
                new PointF(place.X + (ux * OrbRadius * 0.5f) - (uy * 8), place.Y + (uy * OrbRadius * 0.5f) + (ux * 8)),
                new PointF(place.X + (ux * OrbRadius * 0.5f) + (uy * 8), place.Y + (uy * OrbRadius * 0.5f) - (ux * 8)),
            };
            g.FillPolygon(fill, pointer);
            g.DrawPolygon(rim, pointer);

            var circle = new RectangleF(place.X - OrbRadius, place.Y - OrbRadius, 2 * OrbRadius, 2 * OrbRadius);
            g.FillEllipse(fill, circle);
            g.DrawEllipse(rim, circle);
            g.DrawString(item.Name.Length > 0 ? item.Name[..1].ToUpperInvariant() : "?", OrbFont, dark, circle, middle);

            touch(label);
            touch(RectangleF.Inflate(circle, 12, 12)); // with the pointer
            g.FillRectangle(dark, label);
            g.DrawString(text, OrbLabelFont, fill, label.Location);
        }

        g.Restore(saved);
    }
}
