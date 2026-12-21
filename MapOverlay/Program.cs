namespace Poe2Map;

/// <summary>
///     Ayarsiz haritanin giris noktasi. Pencere yok; butun is <see cref="OverlayContext"/>
///     icinde donuyor (tepsi simgesi + overlay). Uygulama kendi adiyla, oldugu yerden
///     calisir - kopyalanma, yeniden adlandirma, gizlenme yok. Tek istisna kullanicinin onayladigi
///     guncelleme: yeni exe ayni klasorde eskisinin yerine ayni adla gecer (UpdateApply).
///
///     Tek ornek: ayni anda iki kopya calisirsa iki overlay ust uste biner. Adlandirilmis
///     mutex ikinci calismayi sessizce durduruyor.
/// </summary>
internal static class Program
{
    internal const string RestartArgument = "--restart";

    [STAThread]
    private static void Main(string[] args)
    {
        // Guncelleme adimi (UpdateApply): eski surumun kapanmasini bekledigi icin tek ornek mutex'inden once.
        if (UpdateApply.Run(args)) { return; }

        // Restart from the tray menu: let the old one finish first, or the single-instance check below turns us away.
        if (args is [RestartArgument, var old] && int.TryParse(old, out var pid))
        {
            try
            {
                using var previous = System.Diagnostics.Process.GetProcessById(pid);
                previous.WaitForExit(10_000);
            }
            catch (ArgumentException)
            {
                // already gone
            }
        }

        // Ayni surec icin tek ornek; mutex adi surece ozel.
        using var single = new Mutex(true, @"Local\Poe2Map.MapOverlay", out var owned);
        if (!owned) { return; }

        // Yakalanmayan her hata diske yazilsin; pencere olmadigi icin sessiz cokme
        // baska turlu gorulemez. Arayuz is parcacigindaki tek bir gecici okuma hatasi
        // da uygulamayi oldurmesin - harita kaybolmasin. %LOCALAPPDATA%\poe2-map\mapoverlay.log
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => CrashLog.Write("arayuz", e.Exception);
        AppDomain.CurrentDomain.UnhandledException +=
            (_, e) => CrashLog.Write("surec", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.Write("gorev", e.Exception);
            e.SetObserved();
        };

        CrashLog.Write("basladi", null);

        // Settings file, logs and number formats stay the same on every language of Windows.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.Dark);
        LiveLight.Start();
        Application.Run(new OverlayContext());
        CrashLog.Write("normal kapandi", null);
    }
}
