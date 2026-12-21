namespace Poe2Map;

/// <summary>What has its own opacity besides the map lines and the health bars.</summary>
internal enum Mark { Paths, Edge, Monsters, Mechanics, Player, ExitIcons }

/// <summary>
///     Exit paths, monster dots, mechanic markers and screen-edge indicators are drawn on their own layer
///     (<c>OverlayLayer</c>), each with its own opacity.
/// </summary>
internal sealed partial class OverlayForm
{
    /// <summary>Percent, indexed by <see cref="Mark"/>.</summary>
    internal int[] MarkOpacity = { 100, 100, 100, 100, 100, 100 };

    private OverlayLayer? markLayer;
    private bool marksShown;

    private Color Faded(Color colour, Mark mark) =>
        Color.FromArgb(Math.Clamp(colour.A * this.MarkOpacity[(int)mark] / 100, 0, 255), colour);

    private Graphics BeginMarks()
    {
        this.markLayer ??= new OverlayLayer();
        return this.markLayer.Begin(this.ClientSize);
    }

    /// <summary>Reports where something was drawn on the layer; what is not reported is not shown.</summary>
    private void Touch(RectangleF area) => this.markLayer?.Touch(area);

    private void Touch(float x, float y, float width, float height) => this.Touch(new RectangleF(x, y, width, height));

    private void EndMarks(Graphics g)
    {
        var started = PaintProfile.Now;
        g.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
        this.marksShown = true;
        this.KeepOnTop(this.markLayer!, this.markLayer!.End(this.PointToScreen(Point.Empty)));
        this.Profile.Add(PaintProfile.Layer, started);
    }
}
