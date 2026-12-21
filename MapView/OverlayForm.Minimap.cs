using System.Drawing.Imaging;

namespace Poe2Map;

/// <summary>
///     The map outline, exit routes, monsters and mechanics over the game's minimap (top right), on their own layer. The minimap is a UI element like the
///     large map, with its own zoom; its projection is the large map's, with the element's own diagonal and the zoom
///     used as it is (the large map multiplies it by 0.187812).
/// </summary>
internal sealed partial class OverlayForm
{
    /// <summary>Settings: draw on the minimap, and with what opacity (percent).</summary>
    internal bool OnMinimap;
    internal int MinimapOpacity = 60;

    private const int MinimapStepMs = 16;
    private const float MinimapIconScale = 0.6f; // of the size chosen for the large map

    private ulong miniMap; // found together with the map anchor (OverlayForm.MapVisible.cs)
    private OverlayLayer? miniLayer;
    private Bitmap? miniImage;
    private long nextMiniStep;
    private bool miniShowing;
    private bool miniLogged;

    private void UpdateMinimap()
    {
        var now = Environment.TickCount64;
        if (now < this.nextMiniStep) { return; }
        this.nextMiniStep = now + MinimapStepMs;

        this.miniShowing = this.DrawMinimap();
        if (!this.miniShowing) { this.miniLayer?.Clear(); }
    }

    private bool DrawMinimap()
    {
        var client = this.ClientSize;
        if (!this.OnMinimap || this.userHidden || this.panelCovers || GameLog.Loading || client.Width <= 0 || client.Height <= 0 ||
            this.gameWindow == IntPtr.Zero || GetForegroundWindow() != this.gameWindow ||
            this.terrain is not { } img || this.Player is not { } player ||
            UiFinder.Reread(this.handle, this.miniMap) is not { Visible: true } mini ||
            mini.Zoom is not (> 0.05f and < 20f) ||
            UiFinder.ElementPosition(this.handle, this.miniMap, client.Width, client.Height) is not { } at)
        {
            return false;
        }

        var (sw, sh) = UiFinder.ScaleValue(mini.ScaleIndex, mini.LocalScale, client.Width, client.Height, 0);
        var frame = new RectangleF(at.X, at.Y, mini.SizeX * sw, mini.SizeY * sh);
        var area = Rectangle.Intersect(Rectangle.Round(frame), new Rectangle(Point.Empty, client));
        if (area.Width < 16 || area.Height < 16) { return false; }

        var angle = 38.7 * Math.PI / 180;
        var scale = Math.Sqrt((frame.Width * frame.Width) + (frame.Height * frame.Height)) * mini.Zoom / 240;
        var cos = scale * Math.Cos(angle);
        var sin = scale * Math.Sin(angle) * (this.FlipY ? -1 : 1);
        var playerX = (player.X / PlayerPos.UnitsPerCell) + this.MapOffsetX;
        var playerY = (player.Y / PlayerPos.UnitsPerCell) + this.MapOffsetY;
        var centre = new PointF(frame.X + (frame.Width / 2) + mini.ShiftX + mini.DefShiftX,
                                frame.Y + (frame.Height / 2) + mini.ShiftY + mini.DefShiftY);
        if (!this.miniLogged)
        {
            this.miniLogged = true;
            CrashLog.Write($"minimap at {area}, zoom {mini.Zoom}", null);
        }

        this.RenderMinimap(img, area, centre, cos, sin, playerX, playerY);

        this.miniLayer ??= new OverlayLayer();
        using (var g = this.miniLayer.Begin(client))
        {
            g.DrawImageUnscaled(this.miniImage!, area.Location);

            // cell -> screen, the player at the minimap's centre
            using var toScreen = new System.Drawing.Drawing2D.Matrix((float)cos, (float)-sin, (float)-cos, (float)-sin,
                (float)(centre.X - ((playerX - playerY) * cos)), (float)(centre.Y + ((playerX + playerY) * sin)));
            this.PaintMinimapIcons(g, area, toScreen, player);
            this.miniLayer.Touch(area);
            g.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
        }

        this.KeepOnTop(this.miniLayer, this.miniLayer.End(this.PointToScreen(Point.Empty)));
        return true;
    }

    /// <summary>
    ///     The same things as on the large map, small and without names: the minimap is about 270 pixels wide.
    ///     What is switched off or faded there is here too.
    /// </summary>
    private void PaintMinimapIcons(Graphics g, Rectangle area, System.Drawing.Drawing2D.Matrix toScreen, PlayerPos player)
    {
        g.SetClip(area);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var cell = new PointF[1];

        PointF Screen(float worldX, float worldY)
        {
            cell[0] = new PointF((worldX / PlayerPos.UnitsPerCell) + this.MapOffsetX, (worldY / PlayerPos.UnitsPerCell) + this.MapOffsetY);
            toScreen.TransformPoints(cell);
            return cell[0];
        }

        // Names go on last, over everything, like the game's own; drawn once all the markers are down.
        var names = new List<(string Text, PointF At, Color Colour, float Above)>();

        var playerCell = CoarseCell(player);
        foreach (var target in this.pathTargets)
        {
            if (this.hiddenPaths.Contains(target.Exit.Name)) { continue; }

            var ex = (target.Exit.X - player.X) / PlayerPos.UnitsPerCell;
            var ey = (target.Exit.Y - player.Y) / PlayerPos.UnitsPerCell;
            if ((ex * ex) + (ey * ey) >= ReachedCells * ReachedCells)
            {
                this.UpdatePath(target, player, playerCell);
                if (target.LastPoints.Length >= 2)
                {
                    var route = (PointF[])target.LastPoints.Clone();
                    toScreen.TransformPoints(route);
                    using var pen = new Pen(this.Faded(target.Pen.Color, Mark.Paths), 1.5f);
                    g.DrawLines(pen, route);
                }
            }

            var at = Screen(target.Exit.X, target.Exit.Y);
            using var brush = new SolidBrush(this.Faded(target.Brush.Color, Mark.ExitIcons));
            g.FillRectangle(brush, at.X - 3, at.Y - 3, 6, 6);
            if (!Unnamed(target.Exit.Name)) { names.Add((target.Exit.Name, at, brush.Color, 4)); }
        }

        var h = this.handle;
        var buffer = new byte[8];
        bool Read(ulong render, out PointF at)
        {
            at = default;
            if (!EntityReader.Read(h, render + EntityReader.RenderPosition, buffer)) { return false; }

            var x = BitConverter.ToSingle(buffer, 0);
            var y = BitConverter.ToSingle(buffer, 4);
            if (!float.IsFinite(x) || !float.IsFinite(y) || x <= 0 || y <= 0) { return false; }

            at = Screen(x, y);
            return true;
        }

        var style = this.icons;
        using var dot = new SolidBrush(Color.Transparent);
        foreach (var (render, rarity) in this.trackedMonsters)
        {
            if (!style.Visible[rarity] || !Read(render, out var at)) { continue; }

            var d = Math.Max(3f, style.Diameter[rarity] * MinimapIconScale);
            dot.Color = this.Faded(RarityBrushes[rarity].Color, Mark.Monsters);
            g.FillEllipse(dot, at.X - (d / 2), at.Y - (d / 2), d, d);
        }

        // The same round marker and letter as at the screen edge. People and waypoints have an icon of the game's own
        // here, so they get a ring round it instead of being covered.
        using var letter = new Font("Segoe UI", 7.5f, FontStyle.Bold);
        using var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        void Marker(string id, string label, PointF at)
        {
            var rgb = MechanicIcons.Rgb(id);
            var colour = this.Faded(Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF), Mark.Mechanics);
            if (colour.A == 0) { return; }

            using var dark = new Pen(Color.FromArgb(colour.A, 20, 20, 20), 3f);
            if (id.StartsWith("NPC", StringComparison.OrdinalIgnoreCase) || id.StartsWith("Waypoint", StringComparison.OrdinalIgnoreCase))
            {
                using var ring = new Pen(colour, 1.5f);
                g.DrawEllipse(dark, at.X - 9, at.Y - 9, 18, 18);
                g.DrawEllipse(ring, at.X - 9, at.Y - 9, 18, 18);
                return;
            }

            const float r = 6.5f;
            names.Add((label, at, colour, r + 1));
            using var fill = new SolidBrush(colour);
            using var ink = new SolidBrush(Color.FromArgb(colour.A, 20, 20, 20));
            g.DrawEllipse(dark, at.X - r, at.Y - r, 2 * r, 2 * r);
            g.FillEllipse(fill, at.X - r, at.Y - r, 2 * r, 2 * r);
            g.DrawString(label.Length > 0 ? label[..1].ToUpperInvariant() : "?", letter, ink, new RectangleF(at.X - r, at.Y - r, 2 * r, (2 * r) + 1), middle);
        }

        foreach (var mechanic in this.mechanics)
        {
            if (Read(mechanic.Render, out var at)) { Marker(mechanic.Id, mechanic.Label, at); }
        }

        foreach (var spot in this.mechanicSpots) { Marker(spot.Id, spot.Label, Screen(spot.X, spot.Y)); }

        this.PaintMinimapNames(g, area, names);
    }

    /// <summary>
    ///     A small name over each marker. People and waypoints are named by the game itself. Where two would cover
    ///     each other the later one goes under its marker, and is left out if that is taken too.
    /// </summary>
    private void PaintMinimapNames(Graphics g, Rectangle area, List<(string Text, PointF At, Color Colour, float Above)> names)
    {
        using var font = new Font("Segoe UI", 7.5f);
        var taken = new List<RectangleF>();
        foreach (var (text, at, colour, above) in names)
        {
            if (colour.A == 0 || !area.Contains(Point.Round(at))) { continue; }

            var size = g.MeasureString(text, font);
            var left = Math.Clamp(at.X - (size.Width / 2), area.Left, Math.Max(area.Left, area.Right - size.Width));
            var place = new RectangleF(left, at.Y - above - size.Height + 2, size.Width, size.Height - 2);
            if (taken.Any(r => r.IntersectsWith(place))) { place.Y = at.Y + above; }
            if (taken.Any(r => r.IntersectsWith(place))) { continue; }

            taken.Add(place);
            using var shadow = new SolidBrush(Color.FromArgb(colour.A, 10, 10, 10));
            using var ink = new SolidBrush(colour);
            foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
            {
                g.DrawString(text, font, shadow, place.X + dx, place.Y - 1 + dy);
            }

            g.DrawString(text, font, ink, place.X, place.Y - 1);
        }
    }

    /// <summary>Each screen pixel looks up its map cells: four samples, their share becomes the pixel's alpha.</summary>
    private unsafe void RenderMinimap(TerrainImage img, Rectangle area, PointF centre, double cos, double sin, double playerX, double playerY)
    {
        if (this.miniImage is null || this.miniImage.Size != area.Size)
        {
            this.miniImage?.Dispose();
            this.miniImage = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        }

        var colour = this.lineColor;
        var opacity = Math.Clamp(this.MinimapOpacity, 0, 100) / 100.0;
        ReadOnlySpan<int> strength = [0, 255, 90, 55]; // by palette number: line, high fill, low fill

        var data = this.miniImage.LockBits(new Rectangle(Point.Empty, area.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (var v = 0; v < area.Height; v++)
            {
                var row = (int*)((byte*)data.Scan0 + (v * data.Stride));
                for (var u = 0; u < area.Width; u++)
                {
                    var sum = 0;
                    for (var s = 0; s < 4; s++)
                    {
                        // screen -> cell: the inverse of x = (cx - cy) * cos, y = -(cx + cy) * sin
                        var across = (area.X + u + 0.5 + SampleX[s] - centre.X) / cos;
                        var down = (area.Y + v + 0.5 + SampleY[s] - centre.Y) / sin;
                        var cx = playerX + ((across - down) / 2);
                        var cy = playerY - ((across + down) / 2);
                        if (cx >= 0 && cy >= 0 && cx < img.Width && cy < img.Height)
                        {
                            sum += strength[img.Index[((int)cy * img.Width) + (int)cx]];
                        }
                    }

                    var a = (int)(sum / 4 * opacity);
                    row[u] = (a << 24) | ((colour.R * a / 255) << 16) | ((colour.G * a / 255) << 8) | (colour.B * a / 255);
                }
            }
        }
        finally
        {
            this.miniImage.UnlockBits(data);
        }
    }
}
