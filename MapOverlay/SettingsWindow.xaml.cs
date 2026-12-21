using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms.Integration;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Grid = System.Windows.Controls.Grid;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ListBoxItem = System.Windows.Controls.ListBoxItem;
using StackPanel = System.Windows.Controls.StackPanel;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace Poe2Map;

/// <summary>
///     Settings window shown over the game (Radar, Atlas, Paths, Mechanics, Loot). Styled with the control
///     templates and palettes in Themes/. Changes apply immediately and are written to disk when it closes.
/// </summary>
internal partial class SettingsWindow : Window
{
    private const int MaxSuggestions = 40;
    private static readonly string[] Units = { "divine", "chaos", "exalted" };

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private sealed record AtlasRow((int, int) Cell, string Text)
    {
        public override string ToString() => this.Text;
    }

    /// <summary>Section shown last, so closing and reopening the window returns to it.</summary>
    private static int lastSection;

    private readonly OverlaySettings settings;
    private readonly Action apply;
    private readonly OverlayForm overlay;
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer atlasTimer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly DispatcherTimer alertIdle = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly NumberBox threshold;
    private ResourceDictionary? palette;
    private string lastUnit;
    private bool loading = true;

    internal SettingsWindow(OverlaySettings settings, Action apply, OverlayForm overlay, System.Drawing.Rectangle area)
    {
        this.settings = settings;
        this.apply = apply;
        this.overlay = overlay;
        this.InitializeComponent();
        this.UsePalette(settings.LightTheme);

        this.ThemeBox.SelectedIndex = settings.LightTheme ? 1 : 0;
        this.ThemeBox.SelectionChanged += (_, _) =>
        {
            settings.LightTheme = this.ThemeBox.SelectedIndex == 1;
            this.UsePalette(settings.LightTheme);
        };

        this.Nav.SelectionChanged += (_, _) =>
        {
            lastSection = this.Nav.SelectedIndex;
            for (var i = 0; i < this.Pages.Children.Count; i++)
            {
                this.Pages.Children[i].Visibility = i == this.Nav.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
            }
        };
        this.Nav.SelectedIndex = lastSection;

        this.BuildRadar();
        this.BuildAtlas();
        this.BuildLists();

        this.lastUnit = Units.Contains(settings.LootUnit) ? settings.LootUnit : "divine";
        this.threshold = new NumberBox(0, 100_000, 0.5m, settings.LootThreshold, _ => this.LootChanged());
        this.BuildLoot();

        this.statusTimer.Tick += (_, _) => this.UpdateStatus();
        this.statusTimer.Start();
        this.UpdateStatus();
        this.loading = false;

        // over the game, owned by the map overlay so the map lines never cover it
        var helper = new WindowInteropHelper(this) { Owner = overlay.Handle };
        this.WindowStartupLocation = WindowStartupLocation.Manual;
        this.SourceInitialized += (_, _) =>
        {
            var round = 2;
            DwmSetWindowAttribute(helper.Handle, 33, ref round, sizeof(int));
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (!this.RestorePlace())
            {
                this.Left = Math.Max(0, (area.X + (area.Width - this.Width * scale) / 2) / scale);
                this.Top = Math.Max(0, (area.Y + (area.Height - this.Height * scale) / 2) / scale);
            }
        };
        // a maximized window without the system frame hangs over the screen edges by the frame's width
        this.StateChanged += (_, _) => this.Root.Padding = new Thickness(this.WindowState == WindowState.Maximized ? 7 : 0);
        ElementHost.EnableModelessKeyboardInterop(this); // typing works inside the WinForms message loop

        this.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !this.CapturingKey && this.Suggestions.Visibility != Visibility.Visible)
            {
                e.Handled = true;
                this.Close();
            }
        };
    }

    /// <summary>The panel was put away (hidden, not destroyed).</summary>
    internal event Action? Dismissed;

    /// <summary>Set before the app exits: from then on Close really closes.</summary>
    private bool shuttingDown;

    /// <summary>
    ///     Closing only hides the window. Building it takes long enough to be noticed (every tab, the whole atlas
    ///     list), so it is built once and shown again.
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (this.shuttingDown) { this.PutAway(); return; }

        e.Cancel = true;
        if (!this.IsVisible) { return; }

        this.Hide();
        this.PutAway();
        this.Dismissed?.Invoke();
    }

    private void PutAway()
    {
        this.statusTimer.Stop();
        this.atlasTimer.Stop();
        this.alertIdle.Stop();
        this.SaveAlerts();
        this.RememberPlace();
        this.settings.Save();
    }

    private void RememberPlace()
    {
        var place = this.WindowState == WindowState.Normal ? new Rect(this.Left, this.Top, this.ActualWidth, this.ActualHeight) : this.RestoreBounds;
        if (place.IsEmpty || place.Width < this.MinWidth || double.IsNaN(place.X)) { return; }

        this.settings.PanelPlace = new Rectangle((int)place.X, (int)place.Y, (int)place.Width, (int)place.Height);
    }

    /// <summary>Puts the window where it was left; false when never moved or that place is no longer on a screen.</summary>
    private bool RestorePlace()
    {
        if (this.settings.PanelPlace is not { } place) { return false; }

        var screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                               SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        // the title bar must be reachable
        if (!screens.Contains(new System.Windows.Point(place.X + place.Width / 2.0, place.Y + 16))) { return false; }

        this.Width = Math.Max(this.MinWidth, Math.Min(place.Width, screens.Width));
        this.Height = Math.Max(this.MinHeight, Math.Min(place.Height, screens.Height));
        this.Left = place.X;
        this.Top = place.Y;
        return true;
    }

    internal void Reveal()
    {
        this.Show();
        this.Activate();
        this.statusTimer.Start();
        this.atlasTimer.Start();
        this.UpdateStatus();
    }

    internal void Shutdown()
    {
        this.shuttingDown = true;
        this.Close();
    }

    /// <summary>True while a key-binding box has focus: it must receive the menu key itself.</summary>
    internal bool CapturingKey => Keyboard.FocusedElement is TextBox { Tag: "key" };

    internal void ShowAtlas() => this.Nav.SelectedIndex = 1;

    private void UsePalette(bool light)
    {
        var name = typeof(SettingsWindow).Assembly.GetName().Name;
        var next = (ResourceDictionary)System.Windows.Application.LoadComponent(
            new Uri($"/{name};component/Themes/{(light ? "Light" : "Dark")}.xaml", UriKind.Relative));
        if (this.palette is not null) { this.Resources.MergedDictionaries.Remove(this.palette); }
        this.Resources.MergedDictionaries.Add(next);
        this.palette = next;
    }

    // ----- shared helpers -----

    private static System.Windows.Media.Brush Solid(System.Drawing.Color c) =>
        new SolidColorBrush(System.Windows.Media.Color.FromRgb(c.R, c.G, c.B));

    private void PickColor(System.Drawing.Color current, Button swatch, Action<System.Drawing.Color> chosen)
    {
        using var dialog = new ColorDialog { Color = current, FullOpen = true };
        var owner = new NativeWindow();
        owner.AssignHandle(new WindowInteropHelper(this).Handle);
        try
        {
            if (dialog.ShowDialog(owner) != System.Windows.Forms.DialogResult.OK) { return; }
        }
        finally
        {
            owner.ReleaseHandle();
        }

        chosen(dialog.Color);
        swatch.Background = Solid(dialog.Color);
        this.apply();
    }

    private void KeyBox(TextBox box, Keys current, Action<Keys> changed, bool allowMouse)
    {
        box.Tag = "key";
        box.IsReadOnly = true;
        box.Cursor = System.Windows.Input.Cursors.Hand;
        box.Text = Describe(current);

        void Choose(Keys chosen)
        {
            changed(chosen);
            box.Text = Describe(chosen);
        }

        static Keys Held()
        {
            var held = Keys.None;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) { held |= Keys.Shift; }
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) { held |= Keys.Alt; }
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) { held |= Keys.Control; }
            return held;
        }

        box.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or
                Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) { return; }

            Choose(key is Key.Delete or Key.Back ? Keys.None : (Keys)KeyInterop.VirtualKeyFromKey(key) | Held());
        };
        box.PreviewMouseDown += (_, e) =>
        {
            if (!allowMouse) { return; }
            var button = e.ChangedButton switch
            {
                MouseButton.Middle => Keys.MButton,
                MouseButton.XButton1 => Keys.XButton1,
                MouseButton.XButton2 => Keys.XButton2,
                _ => Keys.None,
            };
            if (button == Keys.None) { return; }
            e.Handled = true;
            Choose(button | Held());
        };
    }

    private static string Describe(Keys keys)
    {
        var key = keys & Keys.KeyCode;
        if (key == Keys.None) { return "none"; }

        var name = key switch
        {
            >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
            Keys.MButton => "Mouse3",
            Keys.XButton1 => "Mouse4",
            Keys.XButton2 => "Mouse5",
            _ => key.ToString(),
        };

        if (keys.HasFlag(Keys.Shift)) { name = "Shift+" + name; }
        if (keys.HasFlag(Keys.Alt)) { name = "Alt+" + name; }
        if (keys.HasFlag(Keys.Control)) { name = "Ctrl+" + name; }
        return name;
    }

    // ----- radar -----

    /// <summary>Shape, colour and size of the player's own marker, under the monster icons.</summary>
    private void BuildPlayerMarker()
    {
        var shape = new System.Windows.Controls.ComboBox { Width = 100, MinHeight = 24, Padding = new Thickness(8, 2, 8, 2) };
        foreach (var name in Enum.GetNames<PlayerShape>()) { shape.Items.Add(name); }
        shape.SelectedIndex = (int)this.settings.PlayerShape;
        shape.SelectionChanged += (_, _) => { this.settings.PlayerShape = (PlayerShape)shape.SelectedIndex; this.apply(); };

        var swatch = new Button
        {
            Width = 36, Height = 24, MinHeight = 24, MinWidth = 36, Padding = new Thickness(0), Margin = new Thickness(8, 0, 0, 0),
            Background = Solid(this.settings.PlayerColor),
        };
        swatch.Click += (_, _) => this.PickColor(this.settings.PlayerColor, swatch, c => this.settings.PlayerColor = c);

        StackPanel Row(string text, double top, params UIElement[] controls)
        {
            var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, top, 0, 0) };
            row.Children.Add(new TextBlock { Text = text, Style = (Style)this.FindResource("RowLabel"), Width = 110 });
            foreach (var control in controls) { row.Children.Add(control); }
            this.Monsters.Children.Add(row);
            return row;
        }

        Row("Player shape", 8, shape, swatch);
        Row("Player size", 4, new NumberBox(OverlayForm.MinPlayerSize, OverlayForm.MaxPlayerSize, 2, this.settings.PlayerSize, v =>
        {
            this.settings.PlayerSize = (int)v;
            this.apply();
        }));
    }

    private void BuildRadar()
    {
        this.LineColor.Background = Solid(this.settings.LineColor);

        this.Thickness.Content = new NumberBox(1, OverlayForm.MaxThickness, 1, this.settings.Thickness, v =>
        {
            this.settings.Thickness = (int)v;
            this.apply();
        });
        // Every row that has an opacity has its own on/off switch in front; off greys its bar.
        void OpacityRow(string name, bool on, Action<bool> set, int min, int percent, Action<int> fade)
        {
            var bar = new SliderBox(min, 100, percent, v => { fade(v); this.apply(); });
            var box = new CheckBox { Content = name, IsChecked = on, Width = 128, VerticalAlignment = VerticalAlignment.Center };
            void Grey() => (bar.IsEnabled, bar.Opacity) = (box.IsChecked == true, box.IsChecked == true ? 1 : 0.4);
            box.Click += (_, _) =>
            {
                set(box.IsChecked == true);
                Grey();
                this.apply();
            };
            Grey();

            var row = new StackPanel { Style = (Style)this.FindResource("Row") };
            row.Margin = new Thickness(0, 0, 0, 2); // seven of these have to fit
            row.Children.Add(box);
            row.Children.Add(bar);
            this.Opacities.Children.Add(row);
        }

        OpacityRow("Map lines", this.settings.MapLines, v => this.settings.MapLines = v,
            OverlaySettings.MinOpacity, this.settings.Opacity, v => this.settings.Opacity = v);

        string[] marks = { "Exit lines", "Edge markers", "Monster icons", "Map icons", "Player marker", "Exit icons" }; // in the order of Mark
        foreach (var mark in new[] { 0, 5, 1, 2, 3, 4 }) // exit icons listed under exit lines
        {
            var edge = mark == (int)Mark.Edge; // the edge markers' switch is the setting that already existed
            OpacityRow(marks[mark], edge ? this.settings.EdgeIndicators : this.settings.MarkShown[mark],
                v => { if (edge) { this.settings.EdgeIndicators = v; } else { this.settings.MarkShown[mark] = v; } },
                BarStyle.MinOpacity, this.settings.MarkOpacity[mark], v => this.settings.MarkOpacity[mark] = v);
        }

        for (var i = 0; i < OverlayForm.RarityNames.Length; i++)
        {
            var rarity = i;
            var size = new NumberBox(OverlayForm.MinIconSize, OverlayForm.MaxIconSize, 1, this.settings.MonsterSize[rarity], v =>
            {
                this.settings.MonsterSize[rarity] = (int)v;
                this.apply();
            })
            { IsEnabled = this.settings.MonsterVisible[rarity] };

            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 10, Height = 10, Margin = new Thickness(0, 0, 8, 0), Fill = Solid(OverlayForm.RarityColor(rarity)),
            };
            var label = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            label.Children.Add(dot);
            label.Children.Add(new TextBlock { Text = OverlayForm.RarityNames[rarity] });

            var box = new CheckBox { Content = label, Width = 110, IsChecked = this.settings.MonsterVisible[rarity] };
            box.Click += (_, _) =>
            {
                this.settings.MonsterVisible[rarity] = box.IsChecked == true;
                size.IsEnabled = box.IsChecked == true;
                this.apply();
            };

            var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            row.Margin = new Thickness(0, 0, 0, 2); // seven of these have to fit
            row.Children.Add(box);
            row.Children.Add(size);
            this.Monsters.Children.Add(row);
        }

        this.BuildPlayerMarker();
        this.KeyBox(this.FlipKey, this.settings.FlipKey, k => { this.settings.FlipKey = k; this.apply(); }, allowMouse: true);
        this.KeyBox(this.MenuKey, this.settings.MenuKey, k => this.settings.MenuKey = k, allowMouse: false);
        this.Bars.IsChecked = this.settings.EnemyHealthBars;
        this.Bars.Click += (_, _) =>
        {
            this.settings.EnemyHealthBars = this.Bars.IsChecked == true;
            this.apply();
        };
        this.HealthNumbers.IsChecked = this.settings.HealthNumbers;
        this.HealthNumbers.Click += (_, _) =>
        {
            this.settings.HealthNumbers = this.HealthNumbers.IsChecked == true;
            this.apply();
        };
        this.BuildBarCards();
        this.BuildAlerts();
        this.BuildVisuals();
        this.BuildLocal();
        this.MarkersOnScreen.IsChecked = this.settings.MarkersOnScreen;
        this.MarkersOnScreen.Click += (_, _) =>
        {
            this.settings.MarkersOnScreen = this.MarkersOnScreen.IsChecked == true;
            this.apply();
        };
        this.ArrowsNeedMap.IsChecked = this.settings.IndicatorsNeedMap;
        this.ArrowsNeedMap.Click += (_, _) =>
        {
            this.settings.IndicatorsNeedMap = this.ArrowsNeedMap.IsChecked == true;
            this.apply();
        };
        this.GroundPaths.IsChecked = this.settings.GroundPaths;
        this.GroundPaths.Click += (_, _) =>
        {
            this.settings.GroundPaths = this.GroundPaths.IsChecked == true;
            this.apply();
        };
        this.Dangers.IsChecked = this.settings.DangerRings;
        this.Dangers.Click += (_, _) =>
        {
            this.settings.DangerRings = this.Dangers.IsChecked == true;
            this.apply();
        };
        this.Minimap.IsChecked = this.settings.Minimap;
        this.Minimap.Click += (_, _) =>
        {
            this.settings.Minimap = this.Minimap.IsChecked == true;
            this.apply();
        };
        this.MinimapFade.Content = new SliderBox(5, 100, this.settings.MinimapOpacity, v =>
        {
            this.settings.MinimapOpacity = (int)v;
            this.apply();
        });
        this.Updates.IsChecked = this.settings.CheckUpdates;
        this.Updates.Click += (_, _) => this.settings.CheckUpdates = this.Updates.IsChecked == true;
    }

    /// <summary>One table: a header, then a row per rarity.</summary>
    private void BuildBarCards()
    {
        string[] headers = { "Type", "Colour", "Width %", "Height %", "Opacity %", "Right", "Up" };
        for (var c = 0; c < headers.Length; c++)
        {
            this.BarRows.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = c == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        }

        void Place(FrameworkElement element, int row, int column)
        {
            element.VerticalAlignment = VerticalAlignment.Center;
            element.Margin = new Thickness(column == 0 ? 0 : 8, 3, 0, 3);
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            this.BarRows.Children.Add(element);
        }

        this.BarRows.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < headers.Length; c++)
        {
            Place(new TextBlock
            {
                Text = headers[c],
                Style = (Style)this.FindResource("Caption"),
                HorizontalAlignment = c == 0 ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Center,
            }, 0, c);
        }

        for (var i = 0; i < OverlayForm.RarityNames.Length; i++)
        {
            var style = this.settings.BarStyles[i];
            var row = i + 1;
            this.BarRows.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = GridLength.Auto });

            var shown = new CheckBox { Content = OverlayForm.RarityNames[i], IsChecked = style.Show };
            shown.Click += (_, _) => { style.Show = shown.IsChecked == true; this.apply(); };
            Place(shown, row, 0);

            var swatch = new Button { Width = 36, Height = 24, MinHeight = 24, MinWidth = 36, Padding = new Thickness(0), Background = Solid(style.Color) };
            swatch.Click += (_, _) => this.PickColor(style.Color, swatch, c => style.Color = c);
            Place(swatch, row, 1);

            void Number(int column, int min, int max, int step, int start, Action<int> set) =>
                Place(new NumberBox(min, max, step, start, v => { set((int)v); this.apply(); }, compact: true), row, column);

            Number(2, BarStyle.MinSize, BarStyle.MaxSize, 10, style.Width, v => style.Width = v);
            Number(3, BarStyle.MinSize, BarStyle.MaxSize, 10, style.Height, v => style.Height = v);
            Place(new SliderBox(BarStyle.MinOpacity, 100, style.Opacity, v => { style.Opacity = v; this.apply(); }, width: 66), row, 4);
            Number(5, -BarStyle.MaxOffset, BarStyle.MaxOffset, 1, style.OffsetX, v => style.OffsetX = v);
            Number(6, -BarStyle.MaxOffset, BarStyle.MaxOffset, 1, style.OffsetY, v => style.OffsetY = v);
        }
    }

    // Hooks for code kept outside the repository (the Local folder); they do nothing without it.
    partial void BuildLocal();

    partial void RefreshLocal();

    private void BuildAlerts()
    {
        foreach (var (name, alert) in new[] { ("Low life", this.settings.LifeAlert), ("Low mana", this.settings.ManaAlert) })
        {
            var row = new StackPanel { Style = (Style)this.FindResource("Row") };

            var on = new CheckBox { Content = name, Width = 100, IsChecked = alert.On };
            on.Click += (_, _) => { alert.On = on.IsChecked == true; this.apply(); };
            row.Children.Add(on);

            var below = new TextBlock { Text = "below", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            below.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            row.Children.Add(below);
            row.Children.Add(new NumberBox(1, 100_000, 5, alert.Value, v => { alert.Value = (int)v; this.apply(); }));

            var unit = new System.Windows.Controls.ComboBox { Width = 110, MinHeight = 24, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0) };
            unit.Items.Add("percent");
            unit.Items.Add("points");
            unit.SelectedIndex = alert.Percent ? 0 : 1;
            unit.SelectionChanged += (_, _) => { alert.Percent = unit.SelectedIndex == 0; this.apply(); };
            row.Children.Add(unit);

            this.AlertRows.Children.Add(row);
        }

        this.AlertSoundBox.IsChecked = this.settings.AlertSound;
        this.AlertSoundBox.Click += (_, _) =>
        {
            this.settings.AlertSound = this.AlertSoundBox.IsChecked == true;
            this.apply();
        };
    }

    private void LineColorClick(object sender, RoutedEventArgs e) =>
        this.PickColor(this.settings.LineColor, this.LineColor, c => this.settings.LineColor = c);

    private void FlipClick(object sender, RoutedEventArgs e)
    {
        this.overlay.FlipRadar();
        this.UpdateStatus();
    }

    private void UpdateStatus()
    {
        this.RefreshLocal();
        var v = this.overlay.Vitals;
        this.VitalsNow.Text = v.LifeMax > 0 ? $"Now: life {v.Life} / {v.LifeMax}, mana {v.Mana} / {v.ManaMax}" : "Now: not in an area yet";

        this.LootStatus.Text = LootPrices.Status;
        if (this.WatchName.Items.Count == 0 && LootPrices.UniqueNames() is { Length: > 0 } names)
        {
            foreach (var name in names) { this.WatchName.Items.Add(name); }
        }

        foreach (var league in LootPrices.Leagues)
        {
            if (!this.League.Items.Contains(league)) { this.League.Items.Add(league); }
        }
    }

    // ----- atlas -----

    private void BuildAtlas()
    {
        this.Coloring.IsChecked = this.settings.AtlasColoring;
        this.Coloring.Click += (_, _) => { this.settings.AtlasColoring = this.Coloring.IsChecked == true; this.apply(); };
        this.Ring.Content = new NumberBox(4, 60, 1, this.settings.AtlasRing, v => { this.settings.AtlasRing = (int)v; this.apply(); });

        for (var i = 0; i < AtlasLayout.BiomeNames.Length; i++)
        {
            var id = i;
            var swatch = new Button { Width = 30, Height = 20, Padding = new Thickness(0), Background = Solid(this.settings.BiomeColors[id]) };
            swatch.Click += (_, _) => this.PickColor(this.settings.BiomeColors[id], swatch, c => this.settings.BiomeColors[id] = c);

            var name = new Button { Content = AtlasLayout.BiomeNames[id], Margin = new Thickness(6, 0, 0, 0) };
            name.SetResourceReference(StyleProperty, "GhostButtonStyle");
            name.Click += (_, _) => this.Search.Text = AtlasLayout.BiomeNames[id];

            var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
            row.Children.Add(swatch);
            row.Children.Add(name);
            this.Biomes.Children.Add(row);
        }

        this.KeyBox(this.LeagueKey, this.settings.AtlasLeagueKey, k => { this.settings.AtlasLeagueKey = k; this.apply(); }, allowMouse: true);

        this.Search.Text = this.overlay.AtlasQuery;
        this.Search.TextChanged += (_, _) =>
        {
            this.overlay.SetAtlasSearch(this.Search.Text);
            this.FillAtlas();
        };

        this.Alerts.Text = this.settings.AtlasAlerts;
        this.alertIdle.Tick += (_, _) => { this.alertIdle.Stop(); this.SaveAlerts(); };
        this.Alerts.TextChanged += (_, _) =>
        {
            this.Suggest();
            this.alertIdle.Stop();
            this.alertIdle.Start();
        };
        this.Alerts.PreviewKeyDown += this.AlertKey;
        this.Suggestions.PreviewMouseLeftButtonUp += (_, _) => this.PickSuggestion();

        this.atlasTimer.Tick += (_, _) => this.FillAtlas();
        this.atlasTimer.Start();
        this.FillAtlas();
    }

    /// <summary>Unfinished matching maps, chosen targets first, then the closest.</summary>
    private void FillAtlas()
    {
        var all = this.overlay.Atlas.All();
        var tree = this.overlay.AtlasTree;
        var query = this.Search.Text.Trim();
        var targets = this.overlay.AtlasTargets.ToHashSet();

        var rows = all
            .Where(n => targets.Contains((n.X, n.Y)) ||
                        (!n.Completed && !n.Failed && (query.Length == 0 || AtlasModel.Matches(n, query))))
            .Select(n => (n, chosen: targets.Contains((n.X, n.Y)), before: AtlasModel.Route(tree, (n.X, n.Y)).Count - 1))
            .OrderByDescending(t => t.chosen)
            .ThenBy(t => t.before < 0 ? int.MaxValue : t.before)
            .ThenBy(t => t.n.Name)
            .Take(300)
            .Select(t => new AtlasRow(
                (t.n.X, t.n.Y),
                $"{(t.chosen ? "> " : "")}{t.n.Name}  -  {AtlasLayout.BiomeName(t.n.Biome)}  -  " +
                (t.before < 0 ? "no known route" : $"{t.before} maps before") +
                (AtlasHideout.IsHideout(t.n) ? $"  -  {this.overlay.HideoutRewardText((t.n.X, t.n.Y)) ?? "reward not read yet"}" : "")))
            .ToList();

        if (!rows.SequenceEqual(this.Results.Items.Cast<AtlasRow>()))
        {
            var selected = (this.Results.SelectedItem as AtlasRow)?.Cell;
            this.Results.Items.Clear();
            foreach (var row in rows) { this.Results.Items.Add(row); }
            this.Results.SelectedItem = rows.FirstOrDefault(r => r.Cell == selected);
        }

        this.AtlasStatus.Text = all.Count == 0
            ? "Open the atlas in game once."
            : $"{all.Count} maps seen (pan the atlas to see more). Completed and failed maps are not listed. " +
              "Double-click a map to add it as a target.";
    }

    private void ClearSearchClick(object sender, RoutedEventArgs e) => this.Search.Clear();

    private void AddTargetClick(object sender, RoutedEventArgs e)
    {
        if (this.Results.SelectedItem is not AtlasRow row) { return; }
        this.overlay.AddAtlasTarget(row.Cell);
        this.FillAtlas();
    }

    private void RemoveTargetClick(object sender, RoutedEventArgs e)
    {
        if (this.Results.SelectedItem is AtlasRow row) { this.overlay.RemoveAtlasTarget(row.Cell); }
        this.FillAtlas();
    }

    private void ClearTargetsClick(object sender, RoutedEventArgs e)
    {
        this.overlay.ClearAtlasTargets();
        this.FillAtlas();
    }

    // Alerts are saved a second after typing stops (not on every letter), on Enter, on picking and on close.
    private void SaveAlerts()
    {
        var text = this.Alerts.Text.Trim().TrimEnd(',').Trim();
        if (text == this.settings.AtlasAlerts) { return; }
        this.settings.AtlasAlerts = text;
        this.apply();
        this.settings.Save();
    }

    private int WordStart()
    {
        var text = this.Alerts.Text;
        var start = text.LastIndexOf(',') + 1;
        while (start < text.Length && text[start] == ' ') { start++; }
        return start;
    }

    private void Suggest()
    {
        var word = this.Alerts.Text[this.WordStart()..].Trim();
        this.Suggestions.Items.Clear();
        if (word.Length > 0)
        {
            var parts = this.Alerts.Text.Split(',');
            var others = parts.Take(parts.Length - 1).Select(p => p.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var matches = this.overlay.Atlas.All()
                .Select(n => n.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(n => !others.Contains(n))
                .Select(n => (n, rank: n.StartsWith(word, StringComparison.OrdinalIgnoreCase) ? 0
                    : n.Split(' ').Any(w => w.StartsWith(word, StringComparison.OrdinalIgnoreCase)) ? 1 : 2))
                .Where(t => t.rank < 2)
                .OrderBy(t => t.rank)
                .ThenBy(t => t.n, StringComparer.OrdinalIgnoreCase)
                .Take(MaxSuggestions);
            foreach (var match in matches) { this.Suggestions.Items.Add(match.n); }
        }

        this.Suggestions.Visibility = this.Suggestions.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PickSuggestion()
    {
        if (this.Suggestions.SelectedItem is not string name) { return; }
        this.Alerts.Text = this.Alerts.Text[..this.WordStart()] + name;
        this.Alerts.CaretIndex = this.Alerts.Text.Length;
        this.Suggestions.Visibility = Visibility.Collapsed;
        this.SaveAlerts();
        this.Alerts.Focus();
    }

    private void AlertKey(object sender, KeyEventArgs e)
    {
        var open = this.Suggestions.Visibility == Visibility.Visible;
        if (open && e.Key is Key.Down or Key.Up)
        {
            var next = this.Suggestions.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
            this.Suggestions.SelectedIndex = Math.Clamp(next, 0, this.Suggestions.Items.Count - 1);
            this.Suggestions.ScrollIntoView(this.Suggestions.SelectedItem);
            e.Handled = true;
        }
        else if (open && e.Key == Key.Escape)
        {
            this.Suggestions.Visibility = Visibility.Collapsed;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (open && this.Suggestions.SelectedIndex >= 0) { this.PickSuggestion(); }
            else
            {
                this.Suggestions.Visibility = Visibility.Collapsed;
                this.SaveAlerts();
            }

            e.Handled = true;
        }
    }

    // ----- paths and mechanics -----

    private void BuildLists()
    {
        this.PathSearch.TextChanged += (_, _) => this.FillPaths();
        this.IconSearch.TextChanged += (_, _) => this.FillIcons();
        this.FillPaths();
        this.FillIcons();
    }

    private static ListBoxItem Ticked(string text, bool on, Action<bool> changed)
    {
        var box = new CheckBox { Content = new TextBlock { Text = text }, IsChecked = on };
        box.Click += (_, _) => changed(box.IsChecked == true);
        return new ListBoxItem { Content = box };
    }

    private IEnumerable<string> ShownPaths() =>
        this.settings.SeenPaths.Where(n => n.Contains(this.PathSearch.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    private void FillPaths()
    {
        this.Paths_.Items.Clear();
        foreach (var name in this.ShownPaths())
        {
            this.Paths_.Items.Add(Ticked(name, !this.settings.HiddenPaths.Contains(name), on =>
            {
                this.SetPath(name, on);
                this.apply();
            }));
        }

        this.PathEmpty.Visibility = this.settings.SeenPaths.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetPath(string name, bool on)
    {
        if (on) { this.settings.HiddenPaths.Remove(name); }
        else { this.settings.HiddenPaths.Add(name); }
    }

    private void SetPaths(bool on)
    {
        foreach (var name in this.ShownPaths()) { this.SetPath(name, on); }
        this.apply();
        this.FillPaths();
    }

    private void PathsOnClick(object sender, RoutedEventArgs e) => this.SetPaths(true);

    private void PathsOffClick(object sender, RoutedEventArgs e) => this.SetPaths(false);

    private IEnumerable<(string Id, string Text)> ShownIcons() =>
        this.settings.SeenIcons
            .OrderBy(i => !MechanicIcons.DefaultOn(i)).ThenBy(i => MechanicIcons.Label(i)).ThenBy(i => i)
            .Select(id => (Id: id, Text: id == MechanicIcons.Label(id) ? id : $"{MechanicIcons.Label(id)}  ({id})"))
            .Where(r => r.Text.Contains(this.IconSearch.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();

    private void FillIcons()
    {
        this.Icons.Items.Clear();
        foreach (var (id, text) in this.ShownIcons())
        {
            this.Icons.Items.Add(Ticked(text, this.settings.IconEnabled(id), on =>
            {
                this.settings.SetIcon(id, on);
                this.apply();
            }));
        }
    }

    private void SetIcons(bool on)
    {
        foreach (var (id, _) in this.ShownIcons()) { this.settings.SetIcon(id, on); }
        this.apply();
        this.FillIcons();
    }

    private void IconsOnClick(object sender, RoutedEventArgs e) => this.SetIcons(true);

    private void IconsOffClick(object sender, RoutedEventArgs e) => this.SetIcons(false);

    // ----- loot -----

    private void BuildLoot()
    {
        this.LootOn.IsChecked = this.settings.LootEnabled;
        this.LootUniques.IsChecked = this.settings.LootUniques;
        this.LootOn.Click += (_, _) => this.LootChanged();
        this.LootUniques.Click += (_, _) => this.LootChanged();

        this.League.Items.Add(this.settings.LootLeague);
        this.League.Text = this.settings.LootLeague;
        this.League.SelectionChanged += (_, _) =>
        {
            // Text is updated after SelectionChanged
            this.Dispatcher.BeginInvoke(new Action(this.LootChanged));
        };
        this.League.LostKeyboardFocus += (_, _) => this.LootChanged();

        this.Threshold.Content = this.threshold;
        foreach (var unit in Units) { this.Unit.Items.Add(unit); }
        this.Unit.SelectedItem = this.lastUnit;
        this.Unit.SelectionChanged += (_, _) =>
        {
            // the threshold is in the chosen unit: convert it so it keeps the same worth
            var now = (string)(this.Unit.SelectedItem ?? "divine");
            var converted = this.threshold.Value / (decimal)LootPrices.PerDivine(this.lastUnit) * (decimal)LootPrices.PerDivine(now);
            this.lastUnit = now;
            this.threshold.Value = Math.Round(converted, 2);
            this.LootChanged();
        };

        foreach (var name in this.settings.LootWatch) { this.Watched.Items.Add(name); }
        this.WatchName.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { this.WatchAddClick(this, e); }
        };
        LootPrices.LoadLeagues();
    }

    private void LootChanged()
    {
        if (this.loading) { return; }
        this.settings.LootEnabled = this.LootOn.IsChecked == true;
        this.settings.LootUniques = this.LootUniques.IsChecked == true;
        var league = this.League.Text.Trim();
        if (league.Length > 0) { this.settings.LootLeague = league; }
        this.settings.LootThreshold = this.threshold.Value;
        this.settings.LootUnit = this.lastUnit;
        this.apply();
    }

    private void Watch()
    {
        this.settings.LootWatch.Clear();
        this.settings.LootWatch.AddRange(this.Watched.Items.Cast<string>());
        this.apply();
    }

    private void WatchAddClick(object sender, RoutedEventArgs e)
    {
        var text = this.WatchName.Text.Trim();
        if (text.Length > 0 && !this.Watched.Items.Cast<string>().Contains(text, StringComparer.OrdinalIgnoreCase))
        {
            this.Watched.Items.Add(text);
            this.Watch();
        }

        this.WatchName.Text = "";
    }

    private void WatchRemoveClick(object sender, RoutedEventArgs e)
    {
        if (this.Watched.SelectedIndex < 0) { return; }
        this.Watched.Items.RemoveAt(this.Watched.SelectedIndex);
        this.Watch();
    }

    // ----- chrome -----

    private void CloseClick(object sender, RoutedEventArgs e) => this.Close();

    private void SupportClick(object sender, RoutedEventArgs e) => SupportLink.Open();

    /// <summary>Number field with minus and plus buttons; typing and the mouse wheel work too.</summary>
    /// <summary>A drag bar with its value beside it, for percentages. The wheel moves it in steps of five.</summary>
    private sealed class SliderBox : StackPanel
    {
        internal SliderBox(int min, int max, int start, Action<int> changed, double width = 120)
        {
            this.Orientation = System.Windows.Controls.Orientation.Horizontal;
            var slider = new System.Windows.Controls.Slider
            {
                Minimum = min, Maximum = max, Value = Math.Clamp(start, min, max), Width = width,
                SmallChange = 1, LargeChange = 5, IsSnapToTickEnabled = true, TickFrequency = 1,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var text = new TextBlock
            {
                Text = $"{slider.Value:0}", Width = 28, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            slider.ValueChanged += (_, e) =>
            {
                text.Text = $"{e.NewValue:0}";
                changed((int)e.NewValue);
            };
            this.MouseWheel += (_, e) =>
            {
                slider.Value += e.Delta > 0 ? 5 : -5;
                e.Handled = true;
            };

            this.Children.Add(slider);
            this.Children.Add(text);
        }
    }

    private sealed class NumberBox : StackPanel
    {
        private readonly TextBox text = new() { Width = 42, TextAlignment = TextAlignment.Center };
        private readonly decimal min;
        private readonly decimal max;
        private readonly Action<decimal> changed;
        private decimal value;

        internal NumberBox(decimal min, decimal max, decimal step, decimal start, Action<decimal> changed, bool compact = false)
        {
            this.min = min;
            this.max = max;
            this.changed = changed;
            this.value = Math.Clamp(start, min, max);
            this.Orientation = System.Windows.Controls.Orientation.Horizontal;
            this.text.Text = this.value.ToString("0.##");

            Button Step(string glyph, decimal by)
            {
                var button = new Button { Content = glyph, Width = compact ? 18 : 24, MinWidth = 0, Height = 24, MinHeight = 24, Padding = new Thickness(0) };
                button.Click += (_, _) => this.Value = this.value + by;
                return button;
            }

            this.text.Margin = new Thickness(2, 0, 2, 0);
            if (compact)
            {
                this.text.Width = 34;
                this.text.MinWidth = 0;
                this.text.Padding = new Thickness(0);
            }
            this.Children.Add(Step("\u2212", -step));
            this.Children.Add(this.text);
            this.Children.Add(Step("+", step));

            this.text.LostKeyboardFocus += (_, _) => this.Commit();
            this.text.KeyDown += (_, e) => { if (e.Key == Key.Enter) { this.Commit(); } };
            this.MouseWheel += (_, e) =>
            {
                this.Value = this.value + (e.Delta > 0 ? step : -step);
                e.Handled = true;
            };
        }

        internal decimal Value
        {
            get => this.value;
            set
            {
                var next = Math.Clamp(value, this.min, this.max);
                this.text.Text = next.ToString("0.##");
                if (next == this.value) { return; }
                this.value = next;
                this.changed(next);
            }
        }

        private void Commit()
        {
            if (decimal.TryParse(this.text.Text, out var typed)) { this.Value = typed; }
            else { this.text.Text = this.value.ToString("0.##"); }
        }
    }
}
