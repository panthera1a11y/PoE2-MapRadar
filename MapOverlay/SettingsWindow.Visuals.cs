using Wpf = System.Windows.Controls;

namespace Poe2Map;

/// <summary>The "Game visuals" card: which effects to strip from the game's files, and the camera zoom.</summary>
internal sealed partial class SettingsWindow
{
    private static string VisualsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "visuals.txt");

    private static string ZoomFile => Path.Combine(Path.GetDirectoryName(VisualsFile)!, "zoom.txt");

    private void BuildVisuals()
    {
        var panel = new Wpf.StackPanel();
        panel.Children.Add(new Wpf.TextBlock { Text = "Game visuals", Style = (System.Windows.Style)this.FindResource("Title") });
        panel.Children.Add(new Wpf.TextBlock
        {
            Text = "Edits the game's files for more speed and clarity. Unlike the radar this changes the game, and your " +
                   "account can be banned for it. Close the game before Apply or Restore. Apply again after a game patch.",
            Style = (System.Windows.Style)this.FindResource("Caption"),
            TextWrapping = System.Windows.TextWrapping.Wrap,
            Margin = new System.Windows.Thickness(0, 0, 0, 8),
        });

        var saved = File.Exists(VisualsFile) && int.TryParse(File.ReadAllText(VisualsFile), out var n)
            ? (Visuals)n
            : Visuals.Fog | Visuals.Weather | Visuals.Shadows | Visuals.Bloom;

        var boxes = new List<(Visuals Effect, Wpf.CheckBox Box)>();
        foreach (var (effect, text) in new[]
        {
            (Visuals.Fog, "Remove fog"),
            (Visuals.Weather, "Remove weather"),
            (Visuals.Shadows, "Remove shadows"),
            (Visuals.Bloom, "Remove bloom (glow)"),
            (Visuals.Ambient, "Remove ambient effects and particles"),
            (Visuals.PostProcessing, "Remove colour grading and depth of field"),
        })
        {
            var box = new Wpf.CheckBox { Content = text, IsChecked = saved.HasFlag(effect), Margin = new System.Windows.Thickness(0, 4, 0, 4) };
            boxes.Add((effect, box));
            panel.Children.Add(box);
        }

        var zoom = File.Exists(ZoomFile) && decimal.TryParse(File.ReadAllText(ZoomFile), System.Globalization.CultureInfo.InvariantCulture, out var z)
            ? Math.Clamp(z, 1.0m, 3.0m)
            : 1.9m;
        var zoomRow = new Wpf.StackPanel { Orientation = Wpf.Orientation.Horizontal, Margin = new System.Windows.Thickness(0, 8, 0, 0) };
        var zoomValue = new Wpf.ContentControl { VerticalAlignment = System.Windows.VerticalAlignment.Center };
        void ShowZoom() => zoomValue.Content = new NumberBox(1.0m, 3.0m, 0.1m, zoom, v => zoom = v);
        ShowZoom();
        zoomRow.Children.Add(new Wpf.TextBlock { Text = "Camera zoom", Style = (System.Windows.Style)this.FindResource("RowLabel") });
        zoomRow.Children.Add(zoomValue);
        panel.Children.Add(zoomRow);

        var presets = new Wpf.WrapPanel { Margin = new System.Windows.Thickness(0, 6, 0, 0) };
        foreach (var level in new[] { 1.0m, 1.3m, 1.6m, 1.9m, 2.2m, 2.5m })
        {
            var button = new Wpf.Button
            {
                Content = level == 1.0m ? "Off" : level.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                Width = 52,
                Margin = new System.Windows.Thickness(0, 0, 6, 0),
            };
            button.Click += (_, _) => { zoom = level; ShowZoom(); };
            presets.Children.Add(button);
        }

        panel.Children.Add(presets);

        var status = new Wpf.TextBlock
        {
            Style = (System.Windows.Style)this.FindResource("Caption"),
            TextWrapping = System.Windows.TextWrapping.Wrap,
            Margin = new System.Windows.Thickness(0, 8, 0, 0),
        };
        var apply = new Wpf.Button { Content = "Apply", Width = 96, Margin = new System.Windows.Thickness(0, 0, 8, 0) };
        var restore = new Wpf.Button { Content = "Restore original", Width = 140 };
        var row = new Wpf.StackPanel { Orientation = Wpf.Orientation.Horizontal, Margin = new System.Windows.Thickness(0, 8, 0, 0) };
        row.Children.Add(apply);
        row.Children.Add(restore);
        panel.Children.Add(row);
        panel.Children.Add(status);

        async Task Run(bool removeEffects)
        {
            var chosen = boxes.Where(b => b.Box.IsChecked == true).Aggregate(Visuals.None, (all, b) => all | b.Effect);
            apply.IsEnabled = restore.IsEnabled = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(VisualsFile)!);
                File.WriteAllText(VisualsFile, ((int)chosen).ToString());
                File.WriteAllText(ZoomFile, zoom.ToString(System.Globalization.CultureInfo.InvariantCulture));

                var index = GameFiles.FindIndex();
                if (index is null)
                {
                    var pick = new Microsoft.Win32.OpenFolderDialog { Title = "Choose your Path of Exile 2 folder (Steam)" };
                    if (pick.ShowDialog(this) != true || !GameFiles.UseFolder(pick.FolderName))
                    {
                        throw new FileNotFoundException("The Steam install of Path of Exile 2 was not found.");
                    }

                    index = GameFiles.FindIndex()!;
                }

                if (GameFiles.GameRunning) { throw new InvalidOperationException("Close Path of Exile 2 first."); }

                void Log(string line) => this.Dispatcher.BeginInvoke(() => status.Text = line);
                await Task.Run(() => GameFiles.FetchOodle(Log));
                status.Text = "Checking the game files...";
                if (await Task.Run(() => GameFiles.IsModified(index)) &&
                    System.Windows.MessageBox.Show(this,
                        "The game files already carry changes (from this option or another tool). Continuing replaces them. Continue?",
                        "Game visuals", System.Windows.MessageBoxButton.OKCancel) != System.Windows.MessageBoxResult.OK)
                {
                    status.Text = "Nothing changed.";
                    return;
                }

                var effects = removeEffects ? chosen : Visuals.None;
                var level = removeEffects ? zoom : 1.0m;
                await Task.Run(() => GameFiles.Apply(index, effects, level, Log));
                await this.Dispatcher.InvokeAsync(() => status.Text = effects == Visuals.None && level <= 1
                    ? "The original game files are back."
                    : "Done. Start the game.");
            }
            catch (Exception e)
            {
                CrashLog.Write("Game visuals", e);
                status.Text = e.Message;
            }
            finally
            {
                apply.IsEnabled = restore.IsEnabled = true;
            }
        }

        apply.Click += async (_, _) => await Run(removeEffects: true);
        restore.Click += async (_, _) => await Run(removeEffects: false);

        var live = new Wpf.StackPanel();
        live.Children.Add(new Wpf.TextBlock { Text = "Live light", Style = (System.Windows.Style)this.FindResource("Title") });
        live.Children.Add(new Wpf.TextBlock
        {
            Text = "Changes while you play; 100 is the game's own. This writes into the game's memory, which carries a " +
                   "higher risk of a ban than the radar. A new area can take a few seconds to brighten.",
            Style = (System.Windows.Style)this.FindResource("Caption"),
            TextWrapping = System.Windows.TextWrapping.Wrap,
            Margin = new System.Windows.Thickness(0, 0, 0, 8),
        });
        void Slider(string text, float value, Action<float> set)
        {
            var line = new Wpf.StackPanel { Orientation = Wpf.Orientation.Horizontal, Margin = new System.Windows.Thickness(0, 4, 0, 4) };
            line.Children.Add(new Wpf.TextBlock { Text = text, Style = (System.Windows.Style)this.FindResource("RowLabel") });
            line.Children.Add(new SliderBox(100, 500, (int)Math.Round(value * 100), v => set(v / 100f)));
            live.Children.Add(line);
        }

        Slider("Brightness", LiveLight.Brightness, v => LiveLight.Brightness = v);
        Slider("Player light", LiveLight.PlayerLight, v => LiveLight.PlayerLight = v);
        // Writing needs more rights than the radar's reading, above all when the game runs under another account.
        var refused = new Wpf.StackPanel { Visibility = System.Windows.Visibility.Collapsed, Margin = new System.Windows.Thickness(0, 8, 0, 0) };
        refused.Children.Add(new Wpf.TextBlock
        {
            Text = "Not working yet: Windows does not let the radar write to the game. Run it as administrator.",
            Style = (System.Windows.Style)this.FindResource("Caption"),
            TextWrapping = System.Windows.TextWrapping.Wrap,
        });
        var elevate = new Wpf.Button { Content = "Restart as administrator", HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new System.Windows.Thickness(0, 6, 0, 0) };
        elevate.Click += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, $"{Program.RestartArgument} {Environment.ProcessId}")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                });
                Application.Exit();
            }
            catch (System.ComponentModel.Win32Exception) { } // the Windows prompt was declined
        };
        refused.Children.Add(elevate);
        live.Children.Add(refused);
        var watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        watch.Tick += (_, _) => refused.Visibility = LiveLight.Refused ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        watch.Start();
        this.Closed += (_, _) => watch.Stop();

        this.VisualsPage.Children.Add(new Wpf.Border { Style = (System.Windows.Style)this.FindResource("Card"), Child = live });

        this.VisualsPage.Children.Add(new Wpf.Border { Style = (System.Windows.Style)this.FindResource("Card"), Child = panel });
    }
}
