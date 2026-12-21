using System.Drawing.Imaging;

namespace Poe2Map;

/// <summary>
///     The map outline over the game's minimap (top right), on its own layer. The minimap is a UI element like the
///     large map, with its own zoom; its projection is the large map's, with the element's own diagonal and the zoom
///     used as it is (the large map multiplies it by 0.187812).
/// </summary>
internal sealed partial class OverlayForm
{
    /// <summary>Settings: draw on the minimap, and with what opacity (percent).</summary>
    internal bool OnMinimap;
    internal int MinimapOpacity = 60;

    private const int MinimapStepMs = 16;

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
        var centre = new PointF(frame.X + (frame.Width / 2) + mini.ShiftX + mini.DefShiftX,
                                frame.Y + (frame.Height / 2) + mini.ShiftY + mini.DefShiftY);
        if (!this.miniLogged)
        {
            this.miniLogged = true;
            CrashLog.Write($"minimap at {area}, zoom {mini.Zoom}", null);
        }

        this.RenderMinimap(img, area, centre, cos, sin,
                           (player.X / PlayerPos.UnitsPerCell) + this.MapOffsetX, (player.Y / PlayerPos.UnitsPerCell) + this.MapOffsetY);

        this.miniLayer ??= new OverlayLayer();
        using (var g = this.miniLayer.Begin(client))
        {
            g.DrawImageUnscaled(this.miniImage!, area.Location);
            this.miniLayer.Touch(area);
            g.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
        }

        this.KeepOnTop(this.miniLayer, this.miniLayer.End(this.PointToScreen(Point.Empty)));
        return true;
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
