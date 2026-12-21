using System.Diagnostics;

namespace Poe2Map;

/// <summary>
///     Patreon sayfasini tarayicida acar (ayar panelinin alt seridindeki dugme).
/// </summary>
internal static class SupportLink
{
    internal const string Url = "https://www.patreon.com/c/afkhideout";

    internal static void Open()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            CrashLog.Write("patreon sayfasi acilamadi", ex);
        }
    }
}
