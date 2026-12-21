using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Edge indicators: a small orb on the screen edge for each tracked thing that is some way off, on the side
///     it lies on as seen from the player, with its name and distance in grid cells. Drawn whether the game's map
///     is open or not. Tracked: exits/transitions (not the ones hidden in Paths), the mechanics enabled in
///     Mechanics, and unique monsters.
/// </summary>
internal sealed partial class OverlayForm
{
    internal bool EdgeIndicators = true;

    /// <summary>Closer than this (grid cells) the thing is taken to be on screen and gets no orb.</summary>
    private const float IndicatorMinCells = 55f;

    private const float OrbRadius = 13f;

    private static readonly Font OrbFont = new("Segoe UI", 10f, FontStyle.Bold);
    private static readonly Font OrbLabelFont = new("Segoe UI", 8.25f, FontStyle.Bold);

    /// <summary>One thing to point at. Direction is in screen space, Cells the distance.</summary>
    private readonly record struct Indicator(PointF Direction, float Cells, Color Colour, string Name);

    private List<Indicator> CollectIndicators(PlayerPos player)
    {
        var list = new List<Indicator>();
        var h = this.handle;
        if (!this.EdgeIndicators || h == IntPtr.Zero) { return list; }

        // Same isometric projection as the map: the direction on the map is the direction in the world view.
        var angle = 38.7 * Math.PI / 180;
        float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle) * (this.FlipY ? -1f : 1f);

        void Add(float x, float y, Color colour, string name)
        {
            var dx = (x - player.X) / PlayerPos.UnitsPerCell;
            var dy = (y - player.Y) / PlayerPos.UnitsPerCell;
            var cells = MathF.Sqrt((dx * dx) + (dy * dy));
            if (!float.IsFinite(cells) || cells < IndicatorMinCells) { return; }
            list.Add(new Indicator(new PointF((dx - dy) * cos, -(dx + dy) * sin), cells, colour, name));
        }

        foreach (var target in this.pathTargets)
        {
            if (this.hiddenPaths.Contains(target.Exit.Name)) { continue; }
            Add(target.Exit.X, target.Exit.Y, target.Brush.Color, target.Exit.Name);
        }

        var buffer = new byte[8];
        bool Position(ulong render, out float x, out float y)
        {
            x = y = 0;
            if (!EntityReader.Read(h, render + EntityReader.RenderPosition, buffer)) { return false; }
            x = BitConverter.ToSingle(buffer, 0);
            y = BitConverter.ToSingle(buffer, 4);
            return float.IsFinite(x) && float.IsFinite(y) && x > 0 && y > 0;
        }

        static Color MechanicColour(string id)
        {
            var rgb = MechanicIcons.Rgb(id);
            return Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        }

        foreach (var (render, id, label) in this.mechanics)
        {
            if (Position(render, out var x, out var y)) { Add(x, y, MechanicColour(id), label); }
        }

        foreach (var (x, y, id, label) in this.mechanicSpots) { Add(x, y, MechanicColour(id), label); }

        const int Unique = 3;
        if (this.icons.Visible[Unique])
        {
            foreach (var monster in this.trackedMonsters)
            {
                if (monster.Rarity == Unique && Position(monster.Render, out var x, out var y))
                {
                    Add(x, y, RarityColor(Unique), "Unique");
                }
            }
        }

        return list;
    }

    private bool PaintIndicators(Graphics g, PlayerPos player)
    {
        var list = this.CollectIndicators(player);
        if (list.Count == 0) { return false; }

        DrawIndicators(g, this.ClientSize, list, this.MarkOpacity[(int)Mark.Edge], this.Touch);
        return true;
    }

    private static void DrawIndicators(Graphics g, Size client, List<Indicator> list, int opacity, Action<RectangleF> touch)
    {
        Color Faded(Color c) => Color.FromArgb(Math.Clamp(255 * opacity / 100, 0, 255), c);
        // The strip the orbs sit on; the bottom margin keeps them off the life, mana and skill bar.
        var k = client.Height / 1080f;
        var area = RectangleF.FromLTRB(34 * k, 34 * k, client.Width - (34 * k), client.Height - (190 * k));
        var centre = new PointF(client.Width / 2f, client.Height / 2f);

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
            var (dx, dy) = (item.Direction.X, item.Direction.Y);
            var tx = dx > 0 ? (area.Right - centre.X) / dx : dx < 0 ? (area.Left - centre.X) / dx : float.MaxValue;
            var ty = dy > 0 ? (area.Bottom - centre.Y) / dy : dy < 0 ? (area.Top - centre.Y) / dy : float.MaxValue;
            var onSide = tx < ty; // left or right edge
            var scale = Math.Min(tx, ty);
            var spot = new PointF(centre.X + (dx * scale), centre.Y + (dy * scale));

            var text = $"{item.Name}  {item.Cells:F0}";
            var size = g.MeasureString(text, OrbLabelFont);

            // The label sits on the inner side of the orb.
            RectangleF Label(PointF at) => onSide
                ? new RectangleF(dx > 0 ? at.X - OrbRadius - 4 - size.Width : at.X + OrbRadius + 4, at.Y - (size.Height / 2), size.Width, size.Height)
                : new RectangleF(
                    Math.Clamp(at.X - (size.Width / 2), 2, client.Width - size.Width - 2),
                    dy > 0 ? at.Y - OrbRadius - 4 - size.Height : at.Y + OrbRadius + 4,
                    size.Width,
                    size.Height);

            RectangleF Bounds(PointF at) =>
                RectangleF.Union(Label(at), new RectangleF(at.X - OrbRadius, at.Y - OrbRadius, 2 * OrbRadius, 2 * OrbRadius));

            var place = spot;
            for (var step = 1; step <= 40 && taken.Any(r => r.IntersectsWith(Bounds(place))); step++)
            {
                var shift = (step % 2 == 1 ? 1 : -1) * ((step + 1) / 2) * 16f;
                place = onSide
                    ? new PointF(spot.X, Math.Clamp(spot.Y + shift, area.Top, area.Bottom))
                    : new PointF(Math.Clamp(spot.X + shift, area.Left, area.Right), spot.Y);
            }

            taken.Add(Bounds(place));

            using var fill = new SolidBrush(Faded(item.Colour));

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
