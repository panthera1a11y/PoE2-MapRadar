using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>The key that shows and hides the settings panel over the game.</summary>
internal sealed partial class OverlayContext
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    private readonly System.Windows.Forms.Timer menuKeys = new() { Interval = 30 };
    private bool menuKeyWasDown;

    private void StartMenuKey()
    {
        this.menuKeys.Tick += (_, _) => this.PollMenuKey();
        this.menuKeys.Start();
    }

    /// <summary>Polled, not registered as a hotkey, so the key is never taken away from other programs.</summary>
    private void PollMenuKey()
    {
        var chosen = this.settings.MenuKey;
        var key = chosen & Keys.KeyCode;
        var down = key != Keys.None && (GetAsyncKeyState((int)key) & 0x8000) != 0 &&
                   (chosen & Keys.Modifiers) == Control.ModifierKeys;
        var pressed = down && !this.menuKeyWasDown;
        this.menuKeyWasDown = down;
        if (!pressed) { return; }

        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid != (uint)Environment.ProcessId && pid != (uint)this.gamePid) { return; }

        if (this.settingsWindow is { IsVisible: true } open)
        {
            if (!open.CapturingKey) { open.Close(); }
        }
        else
        {
            this.OpenSettings();
        }
    }

    private Rectangle GameArea() =>
        this.gamePid != 0 && this.overlay.Width > 400 ? this.overlay.Bounds : Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);

    private void ReturnToGame()
    {
        if (this.exiting || this.gamePid == 0) { return; }

        try
        {
            using var game = System.Diagnostics.Process.GetProcessById(this.gamePid);
            SetForegroundWindow(game.MainWindowHandle);
        }
        catch (ArgumentException)
        {
            // the game has closed in the meantime
        }
    }
}
