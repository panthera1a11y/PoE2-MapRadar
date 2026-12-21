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
    private readonly record struct Indicator(PointF Direction, float Cells, Color Colour, string Name, PointF? At = null);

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
        // markNear: whether it still gets an orb once it can be seen.
        void Add(float x, float y, Color colour, string name, PointF? lineEnd = null, float? z = null, bool markNear = true)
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
                if (markNear && this.MarkersOnScreen) { list.Add(new Indicator(direction, cells, colour, name, seen)); }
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

            list.Add(new Indicator(direction, cells, colour, name));
        }

        foreach (var target in this.pathTargets)
        {
            if (this.hiddenPaths.Contains(target.Exit.Name) || Unnamed(target.Exit.Name)) { continue; }
            Add(target.Exit.X, target.Exit.Y, target.Brush.Color, target.Exit.Name,
                this.lineEnds.TryGetValue(target.Exit.Key, out var end) ? end : null);
        }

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
            if (Position(render, out var x, out var y, out var z)) { Add(x, y, MechanicColour(id), label, z: z); }
        }

        foreach (var (x, y, id, label) in this.mechanicSpots) { Add(x, y, MechanicColour(id), label); }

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
                    Add(x, y, RarityColor(Unique), "Unique", z: z, markNear: false); // it has its health bar
                }
            }
        }

        return list;
    }

    private bool PaintIndicators(Graphics g, PlayerPos player)
    {
        var list = this.CollectIndicators(player);
        if (list.Count == 0) { return false; }

        DrawIndicators(g, this.ClientSize, this.indicatorOrigin, list, this.MarkOpacity[(int)Mark.Edge], this.Touch);
        return true;
    }

    /// <summary>The parts of the screen the game's own interface fills: life and flasks, mana and skills.</summary>
    private static (RectangleF Life, RectangleF Skills) HudCorners(Size client)
    {
        var k = client.Height / 1080f;
        var top = client.Height - (215 * k);
        return (new RectangleF(0, top, 610 * k, 215 * k), new RectangleF(client.Width - (570 * k), top, 570 * k, 215 * k));
    }

    private static void DrawIndicators(Graphics g, Size client, PointF? origin, List<Indicator> list, int opacity, Action<RectangleF> touch)
    {
        Color Faded(Color c) => Color.FromArgb(Math.Clamp(255 * opacity / 100, 0, 255), c);
        // The strip the orbs sit on. Along the bottom it reaches the edge between the two interface corners and
        // steps up over them.
        var k = client.Height / 1080f;
        var area = RectangleF.FromLTRB(34 * k, 34 * k, client.Width - (34 * k), client.Height - (40 * k));
        var (lifeCorner, skillCorner) = HudCorners(client);
        float Floor(float x) => x < lifeCorner.Right || x > skillCorner.Left ? lifeCorner.Top : area.Bottom;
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

        var taken = new List<RectangleF>();

        // Nearest first: it gets the exact spot, the others move along the edge to make room.
        foreach (var item in list.OrderBy(i => i.Cells))
        {
            // On screen: above the thing, pointing down at it.
            var (dx, dy) = item.At is null ? (item.Direction.X, item.Direction.Y) : (0f, 1f);
            var tx = dx > 0 ? (area.Right - centre.X) / dx : dx < 0 ? (area.Left - centre.X) / dx : float.MaxValue;
            var ty = dy > 0 ? (area.Bottom - centre.Y) / dy : dy < 0 ? (area.Top - centre.Y) / dy : float.MaxValue;
            var onSide = tx < ty; // left or right edge
            var scale = Math.Min(tx, ty);

            // Stop where the ray would enter an interface corner.
            foreach (var corner in new[] { lifeCorner, skillCorner })
            {
                var inX = dx == 0 ? float.NegativeInfinity : ((dx > 0 ? corner.Left : corner.Right) - centre.X) / dx;
                var outX = dx == 0 ? float.PositiveInfinity : ((dx > 0 ? corner.Right : corner.Left) - centre.X) / dx;
                var inY = dy <= 0 ? float.PositiveInfinity : (corner.Top - centre.Y) / dy;
                if (dx == 0 && (centre.X < corner.Left || centre.X > corner.Right)) { continue; }

                var enter = Math.Max(inX, inY);
                if (enter >= 0 && enter <= outX && enter < scale) { (scale, onSide) = (enter, inX > inY); }
            }

            var spot = new PointF(centre.X + (dx * scale), centre.Y + (dy * scale));
            if (item.At is { } at) { (spot, onSide) = (new PointF(at.X, Math.Max(area.Top, at.Y - (30 * k))), false); }

            var text = item.At is null ? $"{item.Name}  {item.Cells:F0}" : item.Name; // in view: no distance
            var size = g.MeasureString(text, OrbLabelFont);

            // The label sits on the inner side of the orb.
            RectangleF Label(PointF at) => item.At is not null
                ? new RectangleF(at.X - (size.Width / 2), at.Y - 5 - size.Height, size.Width, size.Height)
                : onSide
                ? new RectangleF(dx > 0 ? at.X - OrbRadius - 4 - size.Width : at.X + OrbRadius + 4, at.Y - (size.Height / 2), size.Width, size.Height)
                : new RectangleF(
                    Math.Clamp(at.X - (size.Width / 2), 2, client.Width - size.Width - 2),
                    dy > 0 ? at.Y - OrbRadius - 4 - size.Height : at.Y + OrbRadius + 4,
                    size.Width,
                    size.Height);

            RectangleF Bounds(PointF at) => item.At is not null
                ? RectangleF.Union(Label(at), new RectangleF(at.X - 7, at.Y - 5, 14, 14))
                : RectangleF.Union(Label(at), new RectangleF(at.X - OrbRadius, at.Y - OrbRadius, 2 * OrbRadius, 2 * OrbRadius));

            var place = spot;
            for (var step = 1; step <= 40 && taken.Any(r => r.IntersectsWith(Bounds(place))); step++)
            {
                var shift = (step % 2 == 1 ? 1 : -1) * ((step + 1) / 2) * 16f;
                if (item.At is not null) { place = new PointF(spot.X, spot.Y - (step * 16f)); continue; } // stack upwards
                place = onSide
                    ? new PointF(spot.X, Math.Clamp(spot.Y + shift, area.Top, Floor(spot.X)))
                    : new PointF(Math.Clamp(spot.X + shift, area.Left, area.Right), Math.Min(spot.Y, Floor(spot.X + shift)));
            }

            taken.Add(Bounds(place));

            using var fill = new SolidBrush(Faded(item.Colour));

            if (item.At is not null)
            {
                var arrow = new[] { new PointF(place.X - 6, place.Y - 3), new PointF(place.X + 6, place.Y - 3), new PointF(place.X, place.Y + 7) };
                g.FillPolygon(fill, arrow);
                g.DrawPolygon(rim, arrow);
                var name = Label(place);
                touch(name);
                touch(RectangleF.Inflate(new RectangleF(place.X - 6, place.Y - 3, 12, 10), 4, 4));
                g.FillRectangle(dark, name);
                g.DrawString(text, OrbLabelFont, fill, name.Location);
                continue;
            }

            // Pointer towards the thing.
            var length = MathF.Sqrt((dx * dx) + (dy * dy));
            float ux = dx / length, uy = dy / length;
            var pointer = new[]
            {
                new PointF(place.X + (ux * (OrbRadius + 10)), place.Y + (uy * (OrbRadius + 10))),
                new PointF(place.X + (ux * OrbRadius * 0.5f) - (uy * 8), place.Y + (uy * OrbRadius * 0.5f) + (ux * 8)),
                new PointF(place.X + (ux * OrbRadius * 0.5f) + (uy * 8), place.Y + (uy * OrbRadius * 0.5f) - (ux * 8)),
            };
            g.FillPolygon(fill, pointer);
            g.DrawPolygon(rim, pointer);

            var orb = new RectangleF(place.X - OrbRadius, place.Y - OrbRadius, 2 * OrbRadius, 2 * OrbRadius);
            g.FillEllipse(fill, orb);
            g.DrawEllipse(rim, orb);
            g.DrawString(item.Name.Length > 0 ? item.Name[..1].ToUpperInvariant() : "?", OrbFont, dark, orb, middle);

            var label = Label(place);
            touch(label);
            touch(RectangleF.Inflate(orb, 12, 12)); // with the pointer
            g.FillRectangle(dark, label);
            g.DrawString(text, OrbLabelFont, fill, label.Location);
        }

        g.Restore(saved);
    }
}
