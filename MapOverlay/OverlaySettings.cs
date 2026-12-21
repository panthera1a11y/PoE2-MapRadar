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
    internal Color LineColor { get; set; } = Color.FromArgb(125, 206, 117);

    internal int Thickness { get; set; } = 1;

    /// <summary>"oyuncu_sekil / oyuncu_renk / oyuncu_boyut": the player's own marker on the map.</summary>
    internal PlayerShape PlayerShape { get; set; } = PlayerShape.Dot;
    internal Color PlayerColor { get; set; } = OverlayForm.DefaultPlayerColor;
    internal int PlayerSize { get; set; } = 8;

    /// <summary>"menu = Insert": key that shows and hides the settings panel.</summary>
    internal Keys MenuKey { get; set; } = Keys.Insert;

    /// <summary>"tema = dark / light": palette of the settings window (Themes/).</summary>
    internal bool LightTheme { get; set; }

    /// <summary>"pencere = x y width height": where the settings window was left; null until it has been.</summary>
    internal Rectangle? PanelPlace { get; set; }

    internal const int MinOpacity = 20;

    /// <summary>"opaklik = 100": butun overlay'in opakligi, yuzde. Alt sinir harita tamamen kaybolmasin diye.</summary>
    internal int Opacity { get; set; } = 50;

    /// <summary>"opaklik_yol ... = 100": opacity per <see cref="Mark"/>. Not set yet: the same as the map's.</summary>
    internal int[] MarkOpacity { get; } = { -1, -1, -1, -1, -1, -1 };

    /// <summary>Opacity per <see cref="Mark"/> on a first start, with no settings file yet.</summary>
    private static readonly int[] DefaultMarkOpacity = { 50, 100, 70, 75, 100, 100 };

    /// <summary>"goster_..." = acik / kapali: each layer on or off, and "goster_harita" for the map lines.</summary>
    internal bool[] MarkShown { get; } = { true, true, true, true, true, true };
    internal bool MapLines { get; set; } = true;
    private static readonly string[] ShownKeys = { "goster_yol", "goster_isaret", "goster_canavar", "goster_mekanik", "goster_oyuncu", "goster_cikis" };

    private static readonly string[] MarkKeys = { "opaklik_yol", "opaklik_isaret", "opaklik_canavar", "opaklik_mekanik", "opaklik_oyuncu", "opaklik_cikis" };

    /// <summary>"oklar = acik / kapali": screen-edge indicators for exits, mechanics and unique monsters.</summary>
    internal bool EdgeIndicators { get; set; } = true;

    /// <summary>"oklar_ekranda_2 = acik / kapali": markers over things already on screen.</summary>
    internal bool MarkersOnScreen { get; set; } = true;

    /// <summary>"saglik = acik / kapali": health bars over enemies still at full health.</summary>
    internal bool EnemyHealthBars { get; set; } = true;

    /// <summary>"saglik_sayi = acik / kapali": health left and in full over each enemy's bar.</summary>
    internal bool HealthNumbers { get; set; } = true;

    /// <summary>"bar_normal = acik #AD231C 100 100 100 0 0": shown, fill colour, width %, height %, opacity %, right, up.</summary>
    internal BarStyle[] BarStyles { get; } = { new(), new() { Opacity = 80 }, new(), new() { Width = 150, Height = 120 } };

    /// <summary>"warn_life / warn_mana = on|off percent|value number", "warn_sound = on|off".</summary>
    internal VitalAlert LifeAlert { get; } = new() { On = true, Value = 40 };
    internal VitalAlert ManaAlert { get; } = new() { On = true, Value = 60 };
    internal bool AlertSound { get; set; } = true;

    /// <summary>"oklar_harita = acik / kapali": only while the game's map is open.</summary>

    /// <summary>"minimap = acik / kapali", "minimap_opaklik = percent": the map outline over the game's minimap.</summary>
    internal bool Minimap { get; set; } = true;
    internal int MinimapOpacity { get; set; } = 60;
    internal bool IndicatorsNeedMap { get; set; }

    /// <summary>"yol_zemin = acik / kapali": routes to exits and bosses drawn in the game view while the map is closed.</summary>
    internal bool GroundPaths { get; set; } = true;

    /// <summary>"tehlike_2 = acik / kapali": warnings for boss attacks and their volatiles.</summary>
    internal bool DangerRings { get; set; } = true;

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
            if (!File.Exists(FilePath)) { DefaultMarkOpacity.CopyTo(settings.MarkOpacity, 0); return settings; }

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
                    case "oyuncu_sekil" when Enum.TryParse<PlayerShape>(value, true, out var shape) && Enum.IsDefined(shape):
                        settings.PlayerShape = shape;
                        break;
                    case "oyuncu_renk" when int.TryParse(value.TrimStart('#'), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out var own):
                        settings.PlayerColor = Color.FromArgb(255, (own >> 16) & 0xFF, (own >> 8) & 0xFF, own & 0xFF);
                        break;
                    case "oyuncu_boyut" when int.TryParse(value, out var across):
                        settings.PlayerSize = Math.Clamp(across, OverlayForm.MinPlayerSize, OverlayForm.MaxPlayerSize);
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
                    case "saglik_sayi":
                        settings.HealthNumbers = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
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
                    case "oklar_ekranda_2":
                        settings.MarkersOnScreen = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "oklar_harita":
                        settings.IndicatorsNeedMap = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "yol_zemin":
                        settings.GroundPaths = value.Equals("acik", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "tehlike_2": // renamed so that the old "on" default is not carried over
                        settings.DangerRings = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "goster_harita":
                        settings.MapLines = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                        break;
                    case var layer when Array.IndexOf(ShownKeys, layer) is var shown and >= 0:
                        settings.MarkShown[shown] = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "guncelleme":
                        settings.CheckUpdates = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "kalinlik" when int.TryParse(value, out var t):
                        settings.Thickness = Math.Clamp(t, 1, OverlayForm.MaxThickness);
                        break;
                    case "warn_life":
                        ReadAlert(settings.LifeAlert, value);
                        break;
                    case "warn_mana":
                        ReadAlert(settings.ManaAlert, value);
                        break;
                    case "warn_sound":
                        settings.AlertSound = value != "off";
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

        // exit icons used to share the exit lines' opacity
        if (settings.MarkOpacity[5] < 0) { settings.MarkOpacity[5] = settings.MarkOpacity[0]; }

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
                $"oyuncu_sekil = {this.PlayerShape}",
                $"oyuncu_renk  = #{this.PlayerColor.R:X2}{this.PlayerColor.G:X2}{this.PlayerColor.B:X2}",
                $"oyuncu_boyut = {this.PlayerSize}",
                $"opaklik  = {this.Opacity}",
                $"{MarkKeys[0]} = {this.MarkOpacity[0]}",
                $"{MarkKeys[1]} = {this.MarkOpacity[1]}",
                $"{MarkKeys[2]} = {this.MarkOpacity[2]}",
                $"{MarkKeys[3]} = {this.MarkOpacity[3]}",
                $"{MarkKeys[4]} = {this.MarkOpacity[4]}",
                $"{MarkKeys[5]} = {this.MarkOpacity[5]}",
                $"goster_harita = {(this.MapLines ? "acik" : "kapali")}",
                $"{ShownKeys[0]} = {(this.MarkShown[0] ? "acik" : "kapali")}",
                $"{ShownKeys[2]} = {(this.MarkShown[2] ? "acik" : "kapali")}",
                $"{ShownKeys[3]} = {(this.MarkShown[3] ? "acik" : "kapali")}",
                $"{ShownKeys[4]} = {(this.MarkShown[4] ? "acik" : "kapali")}",
                $"{ShownKeys[5]} = {(this.MarkShown[5] ? "acik" : "kapali")}",
                $"oklar    = {(this.EdgeIndicators ? "acik" : "kapali")}",
                $"oklar_ekranda_2 = {(this.MarkersOnScreen ? "acik" : "kapali")}",
                $"saglik   = {(this.EnemyHealthBars ? "acik" : "kapali")}",
                $"saglik_sayi = {(this.HealthNumbers ? "acik" : "kapali")}",
                $"minimap  = {(this.Minimap ? "acik" : "kapali")}",
                $"minimap_opaklik = {this.MinimapOpacity}",
                $"oklar_harita  = {(this.IndicatorsNeedMap ? "acik" : "kapali")}",
                $"yol_zemin     = {(this.GroundPaths ? "acik" : "kapali")}",
                $"tehlike_2     = {(this.DangerRings ? "acik" : "kapali")}",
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
            lines.Add("# Low life / mana warning: on/off, percent or value, number");
            lines.Add($"warn_life = {AlertLine(this.LifeAlert)}");
            lines.Add($"warn_mana = {AlertLine(this.ManaAlert)}");
            lines.Add($"warn_sound = {(this.AlertSound ? "on" : "off")}");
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
            File.WriteAllLines(FilePath + ".tmp", lines);
            File.Move(FilePath + ".tmp", FilePath, overwrite: true); // never a half-written file
        }
        catch
        {
            // Kaydedilemezse bu oturumda yine gecerli; bir sonraki acilista varsayilana doner.
        }
    }

    private static void ReadAlert(VitalAlert alert, string value)
    {
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !int.TryParse(parts[2], out var number)) { return; }

        alert.On = parts[0] == "on";
        alert.Percent = parts[1] != "value";
        alert.Value = Math.Clamp(number, 1, 100_000);
    }

    private static string AlertLine(VitalAlert a) => $"{(a.On ? "on" : "off")} {(a.Percent ? "percent" : "value")} {a.Value}";
}
