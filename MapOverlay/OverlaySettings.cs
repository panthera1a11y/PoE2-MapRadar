using System.Globalization;

namespace Poe2Map;

/// <summary>
///     Haritanin ayarlari: cizgi rengi/kalinligi ve nadirlik basina canavar simgeleri.
///     Diskte duruyor ki exe her acildiginda yeniden secmek gerekmesin.
///
///         %LOCALAPPDATA%\poe2-map\mapoverlay-ayar.txt
///
///     Dosya elle de duzenlenebilir; bozuk satir varsayilani bozmuyor.
/// </summary>
internal sealed partial class OverlaySettings
{
    internal Color LineColor { get; set; } = Color.FromArgb(120, 170, 190);

    internal int Thickness { get; set; } = 2;

    /// <summary>"menu = Insert": key that shows and hides the settings panel.</summary>
    internal Keys MenuKey { get; set; } = Keys.Insert;

    /// <summary>"tema = dark / light": palette of the settings window (Themes/).</summary>
    internal bool LightTheme { get; set; }

    /// <summary>"pencere = x y width height": where the settings window was left; null until it has been.</summary>
    internal Rectangle? PanelPlace { get; set; }

    internal const int MinOpacity = 20;

    /// <summary>"opaklik = 100": butun overlay'in opakligi, yuzde. Alt sinir harita tamamen kaybolmasin diye.</summary>
    internal int Opacity { get; set; } = 100;

    /// <summary>"opaklik_yol ... = 100": opacity per <see cref="Mark"/>. Not set yet: the same as the map's.</summary>
    internal int[] MarkOpacity { get; } = { -1, -1, -1, -1, -1 };

    private static readonly string[] MarkKeys = { "opaklik_yol", "opaklik_isaret", "opaklik_canavar", "opaklik_mekanik", "opaklik_oyuncu" };

    /// <summary>"oklar = acik / kapali": screen-edge indicators for exits, mechanics and unique monsters.</summary>
    internal bool EdgeIndicators { get; set; } = true;

    /// <summary>"saglik = acik / kapali": health bars over enemies still at full health.</summary>
    internal bool EnemyHealthBars { get; set; } = true;

    /// <summary>"bar_normal = acik #AD231C 100 100 100 0 0": shown, fill colour, width %, height %, opacity %, right, up.</summary>
    internal BarStyle[] BarStyles { get; } = { new(), new(), new(), new() };

    /// <summary>"saglik_harita / oklar_harita = acik / kapali": only while the game's map is open.</summary>
    internal bool BarsNeedMap { get; set; } = true;

    /// <summary>"minimap = acik / kapali", "minimap_opaklik = percent": the map outline over the game's minimap.</summary>
    internal bool Minimap { get; set; }
    internal int MinimapOpacity { get; set; } = 60;
    internal bool IndicatorsNeedMap { get; set; } = true;

    /// <summary>"guncelleme = acik / kapali": acilista GitHub'da yeni surum var mi diye bakilsin mi (OverlayContext.Update.cs).</summary>
    internal bool CheckUpdates { get; set; } = true;

    /// <summary>Nadirlik basina simge gorunur mu. Sira: <see cref="OverlayForm.RarityNames"/>.</summary>
    internal bool[] MonsterVisible { get; } = { true, true, true, true };

    /// <summary>Nadirlik basina simge capi (piksel). Sira: <see cref="OverlayForm.RarityNames"/>.</summary>
    internal int[] MonsterSize { get; } =
    {
        OverlayForm.DefaultIconSize, OverlayForm.DefaultIconSize,
        OverlayForm.DefaultIconSize, OverlayForm.DefaultIconSize,
    };

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "poe2-map", "mapoverlay-ayar.txt");

    internal static OverlaySettings Load()
    {
        var settings = new OverlaySettings();
        try
        {
            if (!File.Exists(FilePath)) { Array.Fill(settings.MarkOpacity, settings.Opacity); return settings; }

            foreach (var raw in File.ReadAllLines(FilePath))
            {
                var split = raw.IndexOf('=');
                if (split <= 0) { continue; }

                var key = raw[..split].Trim().ToLowerInvariant();
                var value = raw[(split + 1)..].Trim();

                switch (key)
                {
                    case "renk" when int.TryParse(value.TrimStart('#'), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out var rgb):
                        settings.LineColor = Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
                        break;
                    case "opaklik" when int.TryParse(value, out var o):
                        settings.Opacity = Math.Clamp(o, MinOpacity, 100);
                        break;
                    case "menu" when Enum.TryParse<Keys>(value, true, out var menuKey):
                        settings.MenuKey = menuKey;
                        break;
                    case "pencere" when value.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 4 } at &&
                                        int.TryParse(at[0], out var left) && int.TryParse(at[1], out var top) &&
                                        int.TryParse(at[2], out var width) && int.TryParse(at[3], out var height):
                        settings.PanelPlace = new Rectangle(left, top, width, height);
                        break;
                    case "tema":
                        settings.LightTheme = value.Equals("light", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "oklar":
                        settings.EdgeIndicators = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "saglik":
                        settings.EnemyHealthBars = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "minimap":
                        settings.Minimap = value.Equals("acik", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "minimap_opaklik" when int.TryParse(value, out var faint):
                        settings.MinimapOpacity = Math.Clamp(faint, 5, 100);
                        break;
                    case "saglik_harita":
                        settings.BarsNeedMap = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "oklar_harita":
                        settings.IndicatorsNeedMap = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "guncelleme":
                        settings.CheckUpdates = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "kalinlik" when int.TryParse(value, out var t):
                        settings.Thickness = Math.Clamp(t, 1, OverlayForm.MaxThickness);
                        break;
                    default:
                        ReadMonsterLine(settings, key, value);
                        ReadBarLine(settings, key, value);
                        if (Array.IndexOf(MarkKeys, key) is var mark and >= 0 && int.TryParse(value, out var percent))
                        {
                            settings.MarkOpacity[mark] = Math.Clamp(percent, BarStyle.MinOpacity, 100);
                        }

                        ReadAtlasLine(settings, key, value);
                        ReadPathLine(settings, key, value);
                        ReadFlipLine(settings, key, value);
                        ReadLootLine(settings, key, value);
                        ReadIconLine(settings, key, value);
                        ReadWarLine(settings, key, value);
                        break;
                }
            }
        }
        catch
        {
            // Bozuk dosya varsayilanlarla acilmayi engellemesin.
        }

        for (var i = 0; i < settings.MarkOpacity.Length; i++)
        {
            if (settings.MarkOpacity[i] < 0) { settings.MarkOpacity[i] = settings.Opacity; }
        }

        return settings;
    }

    /// <summary>
    ///     "normal = acik 8" satiri: nadirlik adi = gorunurluk + simge capi. Iki parca
    ///     da istege bagli ve sirasi onemsiz; sayi capi, yazi gorunurlugu belirliyor.
    /// </summary>
    private static void ReadMonsterLine(OverlaySettings settings, string key, string value)
    {
        var rarity = Array.FindIndex(
            OverlayForm.RarityNames,
            n => string.Equals(n, key, StringComparison.OrdinalIgnoreCase));
        if (rarity < 0) { return; }

        foreach (var part in value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, out var size))
            {
                settings.MonsterSize[rarity] = Math.Clamp(size, OverlayForm.MinIconSize, OverlayForm.MaxIconSize);
            }
            else
            {
                settings.MonsterVisible[rarity] = !part.StartsWith("kapali", StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private static void ReadBarLine(OverlaySettings settings, string key, string value)
    {
        if (!key.StartsWith("bar_", StringComparison.Ordinal)) { return; }
        var rarity = Array.FindIndex(OverlayForm.RarityNames, n => string.Equals(n, key[4..], StringComparison.OrdinalIgnoreCase));
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (rarity < 0 || parts.Length < 7) { return; }

        int Number(int i, int fallback, int min, int max) =>
            int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, min, max) : fallback;

        var style = settings.BarStyles[rarity];
        style.Show = !parts[0].Equals("kapali", StringComparison.OrdinalIgnoreCase);
        if (int.TryParse(parts[1].TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            style.Color = Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        }

        style.Width = Number(2, style.Width, BarStyle.MinSize, BarStyle.MaxSize);
        style.Height = Number(3, style.Height, BarStyle.MinSize, BarStyle.MaxSize);
        style.Opacity = Number(4, style.Opacity, BarStyle.MinOpacity, 100);
        style.OffsetX = Number(5, style.OffsetX, -BarStyle.MaxOffset, BarStyle.MaxOffset);
        style.OffsetY = Number(6, style.OffsetY, -BarStyle.MaxOffset, BarStyle.MaxOffset);
    }

    internal void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

            var lines = new List<string>
            {
                "# PoE2 Harita ayari",
                $"renk     = #{this.LineColor.R:X2}{this.LineColor.G:X2}{this.LineColor.B:X2}",
                $"kalinlik = {this.Thickness}",
                $"opaklik  = {this.Opacity}",
                $"{MarkKeys[0]} = {this.MarkOpacity[0]}",
                $"{MarkKeys[1]} = {this.MarkOpacity[1]}",
                $"{MarkKeys[2]} = {this.MarkOpacity[2]}",
                $"{MarkKeys[3]} = {this.MarkOpacity[3]}",
                $"{MarkKeys[4]} = {this.MarkOpacity[4]}",
                $"oklar    = {(this.EdgeIndicators ? "acik" : "kapali")}",
                $"saglik   = {(this.EnemyHealthBars ? "acik" : "kapali")}",
                $"saglik_harita = {(this.BarsNeedMap ? "acik" : "kapali")}",
                $"minimap  = {(this.Minimap ? "acik" : "kapali")}",
                $"minimap_opaklik = {this.MinimapOpacity}",
                $"oklar_harita  = {(this.IndicatorsNeedMap ? "acik" : "kapali")}",
                $"menu     = {this.MenuKey}",
                $"tema     = {(this.LightTheme ? "light" : "dark")}",
                this.PanelPlace is { } p ? $"pencere  = {p.X} {p.Y} {p.Width} {p.Height}" : "",
                $"guncelleme = {(this.CheckUpdates ? "acik" : "kapali")}",
                "",
                "# Canavar simgeleri: acik/kapali ve cap (piksel)",
            };

            for (var i = 0; i < OverlayForm.RarityNames.Length; i++)
            {
                var name = OverlayForm.RarityNames[i].ToLowerInvariant();
                lines.Add($"{name,-8} = {(this.MonsterVisible[i] ? "acik" : "kapali")} {this.MonsterSize[i]}");
            }

            lines.Add("");
            lines.Add("# Enemy health bars: on/off, colour, width %, height %, opacity %, right, up");
            for (var i = 0; i < this.BarStyles.Length; i++)
            {
                var b = this.BarStyles[i];
                lines.Add($"bar_{OverlayForm.RarityNames[i].ToLowerInvariant()} = {(b.Show ? "acik" : "kapali")} " +
                          $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2} {b.Width} {b.Height} {b.Opacity} {b.OffsetX} {b.OffsetY}");
            }

            lines.AddRange(this.AtlasLines());
            lines.AddRange(this.PathLines());
            lines.AddRange(this.IconLines());
            lines.AddRange(this.LootLines());
            lines.AddRange(this.WarLines());
            lines.Add("");
            lines.Add("# Radari tersleyen kisayol");
            lines.Add($"flip = {this.FlipKey}");
            File.WriteAllLines(FilePath, lines);
        }
        catch
        {
            // Kaydedilemezse bu oturumda yine gecerli; bir sonraki acilista varsayilana doner.
        }
    }
}
