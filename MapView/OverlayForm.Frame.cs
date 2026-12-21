using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>
///     Kare temposu (12.12.2026).
///
///     Eskiden her sey 16 ms'lik bir WinForms zamanlayicisindaydi. Windows onu 15.6 ms'lik saat
///     tikine yuvarliyor: bu makinede olculen aralik 31 ms (36 Hz), oyun ise saniyede 200+ kare
///     ciziyor (oyuncu konumu 4.5 ms'de bir degisiyor). Overlay her 31 ms'de bir siciyor, oyunun
///     haritasina gore yururken titriyordu.
///
///     Simdi ayri bir is parcacigi DwmFlush'ta (ekranin bir sonraki birlestirmesi) bekliyor ve
///     arayuz is parcacigina TEK adim gonderiyor; onceki adim bitmeden yenisi gonderilmiyor, yani
///     birikme yok. Adimda okuma ve cizim birlikte (Invalidate + Update): her birlestirmede taze
///     bir kare. En sik MinStepMs'de bir; overlay gizliyken 50 ms'de bir - oyuna donulunce hemen
///     gorunsun diye tamamen durmuyor. Eski zamanlayici yalnizca bekci: is parcacigi bir sebeple
///     durursa adimlar 100 ms'de bir surer.
/// </summary>
internal sealed partial class OverlayForm
{
    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint period);

    [DllImport("kernel32.dll")]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, IntPtr name, uint flags, uint access);

    [DllImport("kernel32.dll")]
    private static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr routine, IntPtr arg, bool resume);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    /// <summary>How often the player's position is looked at; the shortest and the usual time between steps.</summary>
    private const double PollMs = 1.0;
    private const double MinStepMs = 6.0;
    private const double IdleStepMs = 20.0;

    private const int HiddenStepMs = 50;
    private const long WatchdogMs = 100;

    internal readonly PaintProfile Profile = new();

    private int stepQueued;
    private volatile bool paceFast;
    private long lastStepTick;

    /// <summary>
    ///     Son cizilen kare bos muydu (harita kapali, atlas yok, yazi yok). Oyle ise ve yeni kare de
    ///     bos olacaksa cizim atlaniyor: pencere zaten saydam, her karede siyaha boyayip ekrana
    ///     basmak (kare basina ~5 ms) bosa islemci.
    /// </summary>
    private bool lastFrameEmpty;

    private long nextLogPoll;

    /// <summary>
    ///     WinForms cift tamponu (14.12.2026): varsayilan ust siniri 225x96 piksel. Overlay ondan buyuk oldugu icin
    ///     WinForms her karede pencere boyunda gecici bir tampon aciyor (1920x1080'de 8 MB DIB; ilk yazista
    ///     isletim sistemi her sayfayi sifirliyor) ve kare sonunda atiyordu. Sinir en buyuk ekran kadar olunca
    ///     tek tampon her karede yeniden kullaniliyor. Olculen (1920x1080, zemin kopyasi + ekrana basma):
    ///     kare basina 6.1 ms -> 2.3 ms. Her kare butun pencereyi kendisi boyuyor (zemin kopyasi ya da
    ///     siyah), eski karenin artigi kalmaz.
    /// </summary>
    private static void FitPaintBuffer(Size size)
    {
        var max = BufferedGraphicsManager.Current.MaximumBuffer;
        if ((long)size.Width * size.Height <= (long)max.Width * max.Height) { return; }

        BufferedGraphicsManager.Current.MaximumBuffer = new Size(Math.Max(max.Width, size.Width + 1), Math.Max(max.Height, size.Height + 1));
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        FitPaintBuffer(this.ClientSize);
        base.OnClientSizeChanged(e);
    }

    private void StartPacer()
    {
        // Only for the fallback Sleep, on a Windows without the high-resolution timer.
        timeBeginPeriod(1);

        this.timer.Interval = (int)WatchdogMs;
        this.timer.Tick += (_, _) =>
        {
            if (Environment.TickCount64 - Interlocked.Read(ref this.lastStepTick) >= WatchdogMs) { this.Step(); }
        };
        this.timer.Start();

        new Thread(this.PacerLoop) { IsBackground = true, Name = "kare temposu" }.Start();
    }

    /// <summary>
    ///     Steps when the game moves the player, so the overlay changes in step with the game's own frames: with the
    ///     game at 60 FPS, updating 100 times a second moved the map between its frames and read as jitter
    ///     (21.12.2026). Standing still it steps at a plain interval.
    /// </summary>
    private void PacerLoop()
    {
        const uint HighResolution = 0x2;
        const uint TimerAccess = 0x1F0003;
        var tick = CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, HighResolution, TimerAccess);

        var last = Stopwatch.GetTimestamp();
        (float X, float Y) seen = default;
        var view = new byte[64]; // the camera matrix at the last step, and as it is now
        var now = new byte[64];
        while (!this.IsDisposed)
        {
            if (!this.paceFast)
            {
                Thread.Sleep(HiddenStepMs);
            }
            else
            {
                var due = -(long)(PollMs * 10_000); // negative: from now, in 100 ns units
                if (tick != IntPtr.Zero && SetWaitableTimer(tick, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                {
                    WaitForSingleObject(tick, 100);
                }
                else
                {
                    Thread.Sleep(1);
                }

                var since = Ms(Stopwatch.GetTimestamp() - last);
                if (since < MinStepMs) { continue; }

                // What is pinned to the world is drawn from the camera, so its change is the game's next frame; the
                // player's position can be written just before it. Without a camera, the position.
                var camera = this.cameraInUse;
                var moved = camera != 0 && EntityReader.Read(this.handle, camera, now)
                    ? !now.AsSpan().SequenceEqual(view)
                    : LocalPlayer.Current is { } lp && LocalPlayer.ReadPosition(this.handle, lp.Render, lp.Entity) is { } p &&
                      (p.X, p.Y) != seen;
                if (!moved && since < IdleStepMs) { continue; }
            }

            if (LocalPlayer.Current is { } me && LocalPlayer.ReadPosition(this.handle, me.Render, me.Entity) is { } at) { seen = (at.X, at.Y); }
            if (this.cameraInUse is var used and not 0) { EntityReader.Read(this.handle, used, view); }
            last = Stopwatch.GetTimestamp();
            this.QueueStep();
        }

        if (tick != IntPtr.Zero) { Native.CloseHandle(tick); }
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    /// <summary>Bu kare bos mu olacak: hizalama yok, yazi yok, harita cizilmiyor, atlas gorunmuyor.</summary>
    private bool LooksEmpty()
    {
        if (this.calibrating || this.NoticeShowing || this.favours.Length > 0 || this.runeshapeRows.Length > 0) { return false; }
        if (this.terrain is not null && this.Player is not null && !(this.HideWhenMapClosed && !this.mapOpen)) { return false; }

        if (this.ShowDangers && this.Player is not null) { return false; }

        if (this.ShowGroundPaths && this.HideWhenMapClosed && !this.mapOpen && this.terrain is not null && this.Player is not null) { return false; }

        if (!this.IndicatorsNeedMap && !this.panelCovers && this.terrain is not null && this.Player is { } player && this.CollectIndicators(player).Count > 0) { return false; }

        // Atlas yalnizca paneli biliniyorsa ve gorunurse cizilir; gorunurluk ucuz bir zincir okumasi.
        // Oyunun gunlugu atlas kapali diyorsa o okuma da yok.
        if (GameLog.AtlasOpen == false || this.atlasHidden) { return true; }
        var h = this.handle;
        var panel = this.atlasPanel;
        if (h == IntPtr.Zero || panel == 0 || this.atlasBuilt.Count == 0) { return true; }

        var size = this.ClientSize;
        return UiFinder.ChildProjector(h, panel, size.Width, size.Height) is not { Visible: true };
    }

    /// <summary>Hook for code kept outside the repository (the Local folder); does nothing without it.</summary>
    partial void UpdateLocal();

    private void QueueStep()
    {
        if (!this.IsHandleCreated || this.IsDisposed) { return; }
        if (Interlocked.Exchange(ref this.stepQueued, 1) == 1) { return; }

        // Tutamac henuz yok ya da pencere kapandi (ObjectDisposedException de bu turden).
        try { this.BeginInvoke(this.Step); }
        catch (InvalidOperationException) { Volatile.Write(ref this.stepQueued, 0); }
    }

    /// <summary>Bir kare: oyundan oku, pencereyi oyuna oturt, gorunurlugu izle, ciz.</summary>
    private void Step()
    {
        try
        {
            var began = PaintProfile.Now;
            var t = began;
            this.ReadLive();
            this.Profile.Add(PaintProfile.Read, t);

            // Often enough that the overlay is gone as soon as a loading screen appears.
            if (this.handle != IntPtr.Zero && Environment.TickCount64 >= this.nextLogPoll)
            {
                this.nextLogPoll = Environment.TickCount64 + 100;
                GameLog.Poll(this.handle);
            }

            t = PaintProfile.Now;
            this.TrackGameWindow();
            this.FollowGameFocus();
            this.Profile.Add(PaintProfile.Window, t);

            var visible = this.Visible;
            if (visible && !(this.lastFrameEmpty && this.LooksEmpty()))
            {
                t = PaintProfile.Now;
                this.Invalidate();
                this.Update();
                this.Profile.Add(PaintProfile.Paint, t);
            }

            if (!visible) { this.markLayer?.Clear(); }
            t = PaintProfile.Now;
            this.UpdateHealthBars(); // its own window (OverlayForm.HealthBars.cs)
            this.Profile.Add(PaintProfile.Bars, t);

            t = PaintProfile.Now;
            this.UpdateMinimap(); // its own window too (OverlayForm.Minimap.cs)
            this.Profile.Add(PaintProfile.Minimap, t);
            t = PaintProfile.Now;
            this.UpdateVitals(); // low life / mana warning (OverlayForm.Vitals.cs)
            this.UpdateLocal();
            this.Profile.Add(PaintProfile.Other, t);
            if (visible) { this.Profile.Add(PaintProfile.Whole, began); }

            this.paceFast = visible || this.barsShowing || this.miniShowing;
            this.Profile.Step(visible);
        }
        finally
        {
            Interlocked.Exchange(ref this.lastStepTick, Environment.TickCount64);
            Volatile.Write(ref this.stepQueued, 0);
        }
    }
}
