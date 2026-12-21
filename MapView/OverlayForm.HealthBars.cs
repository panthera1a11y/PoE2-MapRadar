using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>How the health bars of one monster rarity look. Offsets are pixels at 1080p; OffsetY is upwards.</summary>
internal sealed class BarStyle
{
    internal static readonly Color GameRed = Color.FromArgb(173, 35, 28);

    internal const int MinSize = 25, MaxSize = 300, MinOpacity = 10, MaxOffset = 200;

    internal bool Show = true;
    internal Color Color = GameRed;
    internal int Width = 100;
    internal int Height = 100;
    internal int Opacity = 100;
    internal int OffsetX;
    internal int OffsetY;
}

/// <summary>
///     Health bars over every enemy, drawn like the game's own, which can then be turned off in the game's options.
///
///     World to screen needs the game's camera matrix. It is found by its shape (a perspective view-projection
///     with the game's fixed 45 degree yaw): m0 = -m4, m1 = m5, m2 = m6, m3 = m7, m8 = 0 (measured 21.12.2026,
///     about 46 copies stay valid while walking). The search takes several seconds, so it runs in the background;
///     a copy is trusted only while it puts the player near the middle of the screen.
/// </summary>
internal sealed partial class OverlayForm
{
    internal bool EnemyHealthBars = true;

    /// <summary>Health left and in full, written inside the bar of a hurt enemy, and always for bosses.</summary>
    internal bool HealthNumbers = true;

    /// <summary>One per rarity, in the order of <see cref="RarityNames"/>.</summary>
    internal BarStyle[] HealthBarStyles = { new(), new(), new(), new() };

    internal bool IndicatorsNeedMap = true;

    private OverlayLayer? barLayer;
    private bool barsShowing;

    /// <summary>Render component address -> Life component address, filled by RefreshMonsters.</summary>
    private volatile Dictionary<ulong, ulong> monsterLife = new();

    private volatile ulong[] cameras = Array.Empty<ulong>();
    private int cameraSearching;
    private long nextCameraSearch;

    private static bool CameraShape(ReadOnlySpan<float> m) =>
        m[0] > 0.3f && m[0] < 10 && m[4] == -m[0] && m[5] == m[1] && m[6] == m[2] && m[7] == m[3] && m[8] == 0 &&
        m[1] > 0.3f && m[1] < 10 && m[3] > 0.1f && m[3] < 0.8f && m[9] < -0.3f && float.IsFinite(m[12]) && m[15] != 1;

    private static PointF? Project(float[] m, float x, float y, float z, Size client)
    {
        var w = (m[3] * x) + (m[7] * y) + (m[11] * z) + m[15];
        if (!(w > 1f)) { return null; }
        var sx = ((m[0] * x) + (m[4] * y) + (m[8] * z) + m[12]) / w;
        var sy = ((m[1] * x) + (m[5] * y) + (m[9] * z) + m[13]) / w;
        if (!float.IsFinite(sx) || !float.IsFinite(sy)) { return null; }
        return new PointF((sx + 1f) * client.Width / 2f, (1f - sy) * client.Height / 2f);
    }

    /// <summary>Memory regions that held a camera before: searched first, which takes milliseconds.</summary>
    private readonly HashSet<ulong> cameraRegions = new();

    /// <summary>
    ///     How far the player is from where the current camera shows them, in normalised screen units: the middle
    ///     horizontally, a little above it vertically (measured 21.12.2026: 0.0, 0.2).
    /// </summary>
    private static float OffCentre(PointF at, Size client) =>
        MathF.Abs((at.X / client.Width * 2f) - 1f) + MathF.Abs(1f - (at.Y / client.Height * 2f) - 0.2f);

    private static bool Plausible(PointF at, Size client) =>
        Math.Abs(at.X - (client.Width / 2f)) <= client.Width * 0.2f && Math.Abs(at.Y - (client.Height / 2f)) <= client.Height * 0.25f;

    private ulong cameraInUse;

    /// <summary>The live camera matrix, or null while it is being searched for.</summary>
    private float[]? Camera(PlayerPos player)
    {
        var bytes = new byte[64];
        var size = this.ClientSize;
        float[]? best = null;
        var bestOff = float.MaxValue;
        var bestAt = 0UL;

        // Some copies are old ones that are no longer updated; the one that puts the player closest to the usual
        // spot is the current one.
        foreach (var address in this.cameras)
        {
            if (!EntityReader.Read(this.handle, address, bytes)) { continue; }
            var m = MemoryMarshal.Cast<byte, float>(bytes).ToArray();
            if (!CameraShape(m) || Project(m, player.X, player.Y, player.Z, size) is not { } at || !Plausible(at, size)) { continue; }

            // Stay with the copy already in use unless another is clearly better: copies differ very slightly, and
            // swapping between them from frame to frame made what is drawn in the world shake.
            var off = OffCentre(at, size) - (address == this.cameraInUse ? 0.03f : 0f);
            if (off < bestOff) { (best, bestOff, bestAt) = (m, off, address); }
        }

        this.cameraInUse = bestAt;
        if (best is null) { this.SearchCamera(); }
        return best;
    }

    private void SearchCamera()
    {
        var now = Environment.TickCount64;
        var h = this.handle;
        var client = this.ClientSize;
        if (h == IntPtr.Zero || now < this.nextCameraSearch || Interlocked.Exchange(ref this.cameraSearching, 1) == 1) { return; }

        new Thread(() =>
        {
            var found = 0;
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                found = this.FindCameras(h, client);
                CrashLog.Write($"camera: {found} matrices found in {clock.Elapsed.TotalSeconds:0.0} s", null);
            }
            catch (Exception ex)
            {
                CrashLog.Write("camera search", ex);
            }
            finally
            {
                // Not again at once: on a loading screen there is nothing to find.
                this.nextCameraSearch = Environment.TickCount64 + (found == 0 ? 4000 : 2000);
                Interlocked.Exchange(ref this.cameraSearching, 0);
            }
        })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "camera search" }.Start();
    }

    private int FindCameras(IntPtr h, Size client)
    {
        var all = new List<(ulong Base, ulong Size)>();
        var mbiSize = (IntPtr)Marshal.SizeOf<Native.MemoryBasicInformation>();
        ulong at = 0x10000;
        while (at < 0x7FFFFFFF0000UL && Native.VirtualQueryEx(h, (IntPtr)at, out var mbi, mbiSize) != IntPtr.Zero)
        {
            var start = (ulong)mbi.BaseAddress.ToInt64();
            var next = start + (ulong)(long)mbi.RegionSize;
            if (next <= at) { break; }
            at = next;

            if (mbi.State == Native.MemCommit && (mbi.Protect == Native.PageReadWrite || mbi.Protect == 0x40))
            {
                all.Add((start, next - start));
            }
        }

        var hits = new List<ulong>();
        var known = all.Where(r => this.cameraRegions.Contains(r.Base)).ToList();
        this.ScanForCameras(h, client, known, hits);
        if (hits.Count == 0) { this.ScanForCameras(h, client, all, hits); }
        if (hits.Count == 0) { this.cameras = Array.Empty<ulong>(); }
        return hits.Count;
    }

    private void ScanForCameras(IntPtr h, Size client, List<(ulong Base, ulong Size)> regions, List<ulong> hits)
    {
        const int Block = 1 << 22;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 3, 1, 6) };
        Parallel.ForEach(regions, options, () => new byte[Block], (region, loop, buffer) =>
        {
            var end = region.Base + region.Size;
            for (var a = region.Base; a < end && !loop.IsStopped; a += Block - 64)
            {
                var n = (int)Math.Min(Block, end - a);
                if (n >= 64 && Native.ReadProcessMemory(h, (IntPtr)a, buffer, (IntPtr)n, out var got) && (long)got == n)
                {
                    var f = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(0, n));
                    for (var i = 0; i + 16 <= f.Length; i++)
                    {
                        if (!(f[i] > 0.3f) || f[i + 4] != -f[i] || !CameraShape(f.Slice(i, 16))) { continue; }

                        // Against where the player is NOW: a full search takes seconds, and they keep moving.
                        if (this.Player is not { } player) { continue; }
                        if (Project(f.Slice(i, 16).ToArray(), player.X, player.Y, player.Z, client) is not { } p || !Plausible(p, client)) { continue; }

                        lock (hits)
                        {
                            hits.Add(a + (ulong)i * 4);
                            this.cameraRegions.Add(region.Base);
                            this.cameras = hits.ToArray(); // usable at once, without waiting for the rest
                            if (hits.Count >= 64) { loop.Stop(); }
                        }
                    }
                }

                if (n < Block) { break; }
            }

            return buffer;
        }, _ => { });
    }

    /// <summary>Bars to draw now, in client pixels, with the fraction of health left.</summary>
    private List<(Rectangle Box, float Health, BarStyle Style, string? Text)> CollectHealthBars(PlayerPos player)
    {
        var bars = new List<(Rectangle, float, BarStyle, string?)>();
        var list = this.trackedMonsters;
        var styles = this.HealthBarStyles;
        if (!this.EnemyHealthBars || this.handle == IntPtr.Zero || list.Length == 0 || this.Camera(player) is not { } camera)
        {
            return bars;
        }

        var lives = this.monsterLife;
        var render = new byte[24]; // world position, then the model's bounds
        var hp = new byte[8];
        var size = this.ClientSize;
        var k = size.Height / 1080f;
        foreach (var (address, rarity) in list)
        {
            var style = styles[Math.Clamp(rarity, 0, styles.Length - 1)];
            if (!style.Show) { continue; }
            if (!lives.TryGetValue(address, out var life) || !EntityReader.Read(this.handle, life + EntityReader.LifeTotal, hp)) { continue; }
            var total = BitConverter.ToInt32(hp, 0);
            var current = BitConverter.ToInt32(hp, 4);
            if (total <= 0 || current <= 0) { continue; }

            if (!EntityReader.Read(this.handle, address + EntityReader.RenderPosition, render)) { continue; }
            var x = BitConverter.ToSingle(render, 0);
            var y = BitConverter.ToSingle(render, 4);
            var z = BitConverter.ToSingle(render, 8);
            var height = BitConverter.ToSingle(render, 20);
            if (!float.IsFinite(height) || height < 0 || height > 2000) { height = 150; }

            // Up is negative in this game. The game's own bar sits at the model's top (checked against it, 21.12.2026).
            if (Project(camera, x, y, z - height, size) is not { } top) { continue; }
            if (top.X <= 0 || top.Y <= 0 || top.X >= size.Width || top.Y >= size.Height) { continue; }

            // The game's bar at 1080p is 60x8 pixels, its bottom edge on that point.
            var width = Math.Max(6, (int)MathF.Round(60 * k * style.Width / 100f));
            var tall = Math.Max(3, (int)MathF.Round(8 * k * style.Height / 100f));

            // With the health written inside, the bar is at least as large as the text needs.
            // Only once it has been hurt; a boss (unique) always.
            var text = this.HealthNumbers && (rarity == 3 || current < total) ? $"{current}/{total}" : null;
            if (text is not null)
            {
                tall = Math.Max(tall, (int)MathF.Round(15 * k));
                width = Math.Max(width, (int)MathF.Ceiling((text.Length * tall * 0.56f) + 8));
            }

            var box = new Rectangle(
                (int)MathF.Round(top.X + (style.OffsetX * k) - (width / 2f)),
                (int)MathF.Round(top.Y - (style.OffsetY * k) - tall),
                width, tall);
            bars.Add((box, Math.Min(1f, (float)current / total), style, text));
        }

        return bars;
    }

    /// <summary>Called every frame step, whether or not the map overlay itself has anything to draw.</summary>
    private void UpdateHealthBars()
    {
        var gameActive = this.gameWindow != IntPtr.Zero && GetForegroundWindow() == this.gameWindow;
        var bars = gameActive && !GameLog.Loading && !this.panelCovers && this.Player is { } player
            ? this.CollectHealthBars(player)
            : null;

        this.barsShowing = bars is { Count: > 0 };
        if (!this.barsShowing)
        {
            this.barLayer?.Clear();
            return;
        }

        this.barLayer ??= new OverlayLayer();
        var shown = this.barLayer.Present(bars!, this.PointToScreen(Point.Empty), this.ClientSize);
        this.KeepOnTop(this.barLayer, shown);
    }

    /// <summary>The game can come to the front of a topmost window.</summary>
    private void KeepOnTop(OverlayLayer layer, bool shown)
    {
        if (!shown && Environment.TickCount64 < layer.NextRaise) { return; }
        layer.NextRaise = Environment.TickCount64 + 1000;

        if (GetForegroundWindow() == this.gameWindow) { SetWindowPos(layer.Handle, HwndTopMost, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate); }
    }

    /// <summary>
    ///     A click-through window with per-pixel alpha, for what needs its own opacity: the map overlay has a single
    ///     opacity for everything on it. Used for the health bars and for the markers (OverlayForm.Marks.cs).
    /// </summary>
    private sealed class OverlayLayer : Form
    {
        // The game's own bar, sampled from screenshots (21.12.2026): a near-black outline at the sides, a brown frame
        // inside it, a fill shaded row by row and a brown empty part.
        private static readonly Color Outline = Color.FromArgb(20, 9, 7);
        private static readonly Color Frame = Color.FromArgb(37, 23, 20);
        private static readonly float[] Shade = { 0.42f, 0.80f, 1f, 0.86f, 0.69f, 0.50f };

        private static readonly Color[] Empty =
        {
            Color.FromArgb(52, 30, 23), Color.FromArgb(51, 26, 19), Color.FromArgb(45, 22, 16),
            Color.FromArgb(37, 18, 14), Color.FromArgb(30, 15, 12), Color.FromArgb(30, 16, 12),
        };

        private readonly SolidBrush brush = new(Color.Transparent);
        private IntPtr memory;
        private IntPtr dib;
        private IntPtr previous;
        private Bitmap? canvas;
        private Rectangle drawn;
        private IntPtr bits;

        internal OverlayLayer()
        {
            this.FormBorderStyle = FormBorderStyle.None;
            this.ShowInTaskbar = false;
            this.StartPosition = FormStartPosition.Manual;
            this.Bounds = new Rectangle(0, 0, 1, 1);
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate | WsExTopMost;
                return cp;
            }
        }

        internal long NextRaise;

        // What the last frame and this one drew on. Only those parts are wiped and sent to the screen: doing the
        // whole game window every frame nearly halved the frame rate (measured 21.12.2026).
        private List<Rectangle> touched = new();
        private List<Rectangle> before = new();
        private Point sentTo;

        /// <summary>An empty canvas the size of the game to draw on; show it with <see cref="End"/>.</summary>
        internal Graphics Begin(Size client)
        {
            this.Fit(client);

            // A frame abandoned half way has drawn too: wipe that as well.
            this.before.AddRange(this.touched);
            this.touched.Clear();
            var stride = client.Width * 4;
            foreach (var r in this.before)
            {
                for (var y = r.Top; y < r.Bottom; y++) { ZeroMemory(this.bits + (y * stride) + (r.X * 4), r.Width * 4); }
            }

            return Graphics.FromImage(this.canvas!);
        }

        /// <summary>Everything drawn after <see cref="Begin"/> has to be reported here.</summary>
        internal void Touch(RectangleF area)
        {
            if (this.canvas is null || !float.IsFinite(area.X + area.Y + area.Width + area.Height)) { return; }

            var size = this.canvas.Size;
            var r = Rectangle.FromLTRB(
                (int)Math.Clamp(area.Left - 3, 0, size.Width), (int)Math.Clamp(area.Top - 3, 0, size.Height),
                (int)Math.Clamp(area.Right + 4, 0, size.Width), (int)Math.Clamp(area.Bottom + 4, 0, size.Height));
            if (r.Width > 0 && r.Height > 0) { this.touched.Add(r); }
        }

        /// <summary>Shows what was drawn. True when the window was just shown.</summary>
        internal bool End(Point origin)
        {
            var whole = new Rectangle(Point.Empty, this.canvas!.Size);
            var dirty = Rectangle.Empty;
            foreach (var r in this.before.Concat(this.touched))
            {
                dirty = dirty.IsEmpty ? r : Rectangle.Union(dirty, r);
            }

            (this.before, this.touched) = (this.touched, this.before);
            this.touched.Clear();

            // A window that was hidden or has moved gets everything.
            if (!this.Visible || origin != this.sentTo) { dirty = whole; }
            this.sentTo = origin;
            return !dirty.IsEmpty && this.Push(origin, whole, dirty);
        }

        private unsafe bool Push(Point origin, Rectangle area, Rectangle dirty)
        {
            var shown = !this.Visible;
            if (shown) { this.Show(); }

            var at = new Point(origin.X + area.X, origin.Y + area.Y);
            var size = area.Size;
            var source = area.Location;
            var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = 1 };
            // The changed part is given relative to the window, not to the canvas: the two differ when only the bars'
            // own box is sent, and a rectangle outside the window painted nothing (bars vanished near the player).
            var changed = new NativeRect
            {
                Left = dirty.Left - area.X, Top = dirty.Top - area.Y, Right = dirty.Right - area.X, Bottom = dirty.Bottom - area.Y,
            };
            var info = new LayeredUpdate
            {
                Size = sizeof(LayeredUpdate), At = &at, Extent = &size, Source = this.memory, SourceAt = &source,
                Blend = &blend, Flags = 2, Dirty = &changed,
            };
            UpdateLayeredWindowIndirect(this.Handle, &info);
            return shown;
        }

        internal void Clear()
        {
            if (this.Visible) { this.Hide(); }
        }

        /// <summary>Draws the bars over the client area at <paramref name="origin"/>. True when the window was just shown.</summary>
        internal bool Present(List<(Rectangle Box, float Health, BarStyle Style, string? Text)> bars, Point origin, Size client)
        {
            if (client.Width <= 0 || client.Height <= 0) { return false; }
            this.Fit(client);

            var area = bars[0].Box;
            foreach (var bar in bars) { area = Rectangle.Union(area, bar.Box); }
            area.Intersect(new Rectangle(Point.Empty, client));
            if (area.Width <= 0 || area.Height <= 0) { this.Clear(); return false; }

            using (var g = Graphics.FromImage(this.canvas!))
            {
                // Pixels are replaced, not blended: the parts of a bar overlap and must not add up their opacity.
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                this.Fill(g, Color.Transparent, this.drawn);
                this.Fill(g, Color.Transparent, area);
                var side = Math.Max(1, (int)MathF.Round(client.Height / 1080f));
                foreach (var bar in bars) { this.Draw(g, bar.Box, bar.Health, bar.Style, side); }

                // Letters are blended over what is there, with a dark edge so they read on any ground.
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                foreach (var bar in bars)
                {
                    if (bar.Text is null) { continue; }
                    var alpha = Math.Clamp(bar.Style.Opacity * 255 / 100, 0, 255);
                    using var path = new GraphicsPath();
                    path.AddString(bar.Text, FontFamily.GenericSansSerif, (int)FontStyle.Bold, bar.Box.Height * 0.86f, Point.Empty, StringFormat.GenericTypographic);

                    // Centred on the digits themselves, not on the font's line, which leaves room below them.
                    var ink = path.GetBounds();
                    using var move = new Matrix();
                    move.Translate(bar.Box.X + ((bar.Box.Width - ink.Width) / 2f) - ink.X, bar.Box.Y + ((bar.Box.Height - ink.Height) / 2f) - ink.Y);
                    path.Transform(move);

                    using var edge = new Pen(Color.FromArgb(alpha, 0, 0, 0), 2.4f) { LineJoin = LineJoin.Round };
                    g.DrawPath(edge, path);
                    this.brush.Color = Color.FromArgb(alpha, 255, 255, 255);
                    g.FillPath(this.brush, path);
                }
            }

            this.drawn = area;
            return this.Push(origin, area, area);
        }

        private void Draw(Graphics g, Rectangle box, float health, BarStyle style, int side)
        {
            var alpha = Math.Clamp(style.Opacity * 255 / 100, 0, 255);
            void Part(Color c, Rectangle r) => this.Fill(g, Color.FromArgb(alpha, c), r);

            Part(Outline, box);
            Part(Frame, new Rectangle(box.X + side, box.Y, box.Width - (2 * side), box.Height));

            var inner = box.Height - (2 * side);
            var full = box.Width - (4 * side);
            if (inner <= 0 || full <= 0) { return; }

            var filled = Math.Max(1, (int)MathF.Round(full * health));
            for (var row = 0; row < inner; row++)
            {
                var shade = row * Shade.Length / inner;
                var f = Shade[shade];
                var color = Color.FromArgb((int)(style.Color.R * f), (int)(style.Color.G * f), (int)(style.Color.B * f));
                Part(Empty[shade], new Rectangle(box.X + (2 * side), box.Y + side + row, full, 1));
                Part(color, new Rectangle(box.X + (2 * side), box.Y + side + row, filled, 1));
            }
        }

        private void Fill(Graphics g, Color color, Rectangle r)
        {
            this.brush.Color = color;
            g.FillRectangle(this.brush, r);
        }

        /// <summary>One premultiplied-alpha bitmap the size of the game, kept between frames.</summary>
        private void Fit(Size client)
        {
            if (this.canvas is { } have && have.Size == client) { return; }

            this.Release();
            var header = new BitmapInfoHeader
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = client.Width, Height = -client.Height, Planes = 1, BitCount = 32,
            };
            this.memory = CreateCompatibleDC(IntPtr.Zero);
            this.dib = CreateDIBSection(this.memory, ref header, 0, out this.bits, IntPtr.Zero, 0);
            this.previous = SelectObject(this.memory, this.dib);
            this.canvas = new Bitmap(client.Width, client.Height, client.Width * 4, PixelFormat.Format32bppPArgb, bits);
            this.drawn = Rectangle.Empty;
            this.touched.Clear();
            this.before.Clear();
        }

        private void Release()
        {
            this.canvas?.Dispose();
            this.canvas = null;
            if (this.memory == IntPtr.Zero) { return; }

            SelectObject(this.memory, this.previous);
            DeleteObject(this.dib);
            DeleteDC(this.memory);
            this.memory = IntPtr.Zero;
        }

        protected override void Dispose(bool disposing)
        {
            this.Release();
            if (disposing) { this.brush.Dispose(); }
            base.Dispose(disposing);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            internal int Size, Width, Height;
            internal short Planes, BitCount;
            internal int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BlendFunction
        {
            internal byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr dc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr item);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            internal int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct LayeredUpdate
        {
            internal int Size;
            internal IntPtr Screen;
            internal Point* At;
            internal Size* Extent;
            internal IntPtr Source;
            internal Point* SourceAt;
            internal int ColorKey;
            internal BlendFunction* Blend;
            internal int Flags;
            internal NativeRect* Dirty;
        }

        [DllImport("user32.dll")]
        private static extern unsafe bool UpdateLayeredWindowIndirect(IntPtr window, LayeredUpdate* info);

        [DllImport("kernel32.dll", EntryPoint = "RtlZeroMemory")]
        private static extern void ZeroMemory(IntPtr at, nint length);
    }
}
