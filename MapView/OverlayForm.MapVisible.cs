namespace Poe2Map;

/// <summary>
///     Reads from the game whether its large map is open, so the radar does not have to guess from Tab presses.
///
///     The large-map element itself always says "visible". What does change (measured 21.12.2026) is its neighbour:
///     under the game's UI root one container holds the minimap frame (402x402) and, beside it, an empty anchor at
///     the centre of the screen. The minimap frame is visible while the large map is closed; the anchor is visible
///     exactly while it is open. If the anchor cannot be found (the UI changed in a patch) the Tab tracking is used.
///
///     The anchor stays visible behind the game's windows, so those are watched too (recorded 21.12.2026). Full-screen
///     views hide the anchor's container, which is the whole HUD. Side panels, shop windows and the like are large
///     children of the UI root next to that container, switched on while they are open.
/// </summary>
internal sealed partial class OverlayForm
{
    private const float MinimapSize = 402f;

    private ulong mapAnchor;
    private long nextAnchorSearch;
    private ulong anchorElement; // the map element the anchor was found from
    private bool? gameMapWasOpen;

    private const float PanelSize = 900f;

    /// <summary>A game window is open over the map: nothing of the radar should be drawn on top of it.</summary>
    private bool panelCovers;

    /// <summary>
    ///     Large root children that have been seen hidden. Only those count: a few large ones are always "visible"
    ///     although they show nothing, and they are never hidden.
    /// </summary>
    private readonly HashSet<ulong> gamePanels = new();
    private long nextPanelScan;

    /// <summary>Flip key / "Flip radar": hides the radar although the game's map is open.</summary>
    private bool userHidden;

    /// <summary>
    ///     How far the arrow keys have moved the game's map, in screen pixels: the anchor's Shift (+0x350).
    ///     Measured 21.12.2026: it changed 1:1 with the game's own player marker. Null when it cannot be read.
    /// </summary>
    private PointF? GameMapPan() =>
        UiFinder.Reread(this.handle, this.mapAnchor) is { } anchor &&
        Math.Abs(anchor.ShiftX) < 20000 && Math.Abs(anchor.ShiftY) < 20000
            ? new PointF(anchor.ShiftX, anchor.ShiftY)
            : null;

    /// <summary>True or false as the game shows it; null when it cannot be read.</summary>
    private bool? GameMapOpen()
    {
        // A new map element means a new UI tree: the old anchor stays readable but never changes again.
        if (this.anchorElement != this.MapElement)
        {
            this.anchorElement = this.MapElement;
            this.mapAnchor = 0;
            this.miniMap = 0;
            this.nextAnchorSearch = 0;
        }

        if (UiFinder.Reread(this.handle, this.mapAnchor) is not { } anchor)
        {
            this.mapAnchor = 0;
            var now = Environment.TickCount64;
            if (now < this.nextAnchorSearch) { return null; }
            this.nextAnchorSearch = now + 2000;

            this.mapAnchor = this.FindMapAnchor();
            if (UiFinder.Reread(this.handle, this.mapAnchor) is not { } found) { return null; }
            anchor = found;
            this.userHidden = false;
            this.gamePanels.Clear();
            this.nextPanelScan = 0;
            CrashLog.Write($"game map state read from memory, anchor 0x{this.mapAnchor:X}", null);
        }

        if (this.gameMapWasOpen != anchor.Visible)
        {
            this.gameMapWasOpen = anchor.Visible;
            CrashLog.Write($"game map {(anchor.Visible ? "open" : "closed")}", null);
        }

        var covered = this.CoveredByPanel(anchor);
        if (covered != this.panelCovers)
        {
            this.panelCovers = covered;
            CrashLog.Write($"game window {(covered ? "open" : "closed")} over the map", null);
        }

        return anchor.Visible && !covered;
    }

    private bool CoveredByPanel(UiFinder.UiElement anchor)
    {
        if (UiFinder.Reread(this.handle, anchor.ParentPtr) is not { } hud) { return false; }
        if (!hud.Visible) { return true; }

        var now = Environment.TickCount64;
        if (now >= this.nextPanelScan)
        {
            this.nextPanelScan = now + 500;
            foreach (var address in this.Children(hud.ParentPtr))
            {
                if (address != hud.Address && UiFinder.Reread(this.handle, address) is { Visible: false } e &&
                    e.SizeX >= PanelSize && e.SizeY >= PanelSize)
                {
                    this.gamePanels.Add(address);
                }
            }
        }

        foreach (var address in this.gamePanels)
        {
            if (UiFinder.Reread(this.handle, address) is { Visible: true }) { return true; }
        }

        return false;
    }

    private ulong FindMapAnchor()
    {
        // large map -> map parent -> game UI root
        if (UiFinder.Reread(this.handle, this.MapElement) is not { } map ||
            UiFinder.Reread(this.handle, map.ParentPtr) is not { } parent)
        {
            return 0;
        }

        foreach (var containerAddress in this.Children(parent.ParentPtr))
        {
            if (UiFinder.Reread(this.handle, containerAddress) is not { } container) { continue; }

            var children = this.Children(containerAddress)
                .Select(a => UiFinder.Reread(this.handle, a))
                .OfType<UiFinder.UiElement>()
                .ToList();
            var minimap = children.FirstOrDefault(c => Math.Abs(c.SizeX - MinimapSize) < 1f && Math.Abs(c.SizeY - MinimapSize) < 1f);
            if (minimap.Address == 0) { continue; }

            this.miniMap = minimap.Address;

            foreach (var c in children)
            {
                if (c.SizeX == 0 && c.SizeY == 0 &&
                    Math.Abs(c.RelX - (container.SizeX / 2f)) < 2f && Math.Abs(c.RelY - (container.SizeY / 2f)) < 2f)
                {
                    return c.Address;
                }
            }
        }

        return 0;
    }

    /// <summary>An element's child list: a vector of pointers at +0x10 (first) and +0x18 (end).</summary>
    private IEnumerable<ulong> Children(ulong element)
    {
        var header = new byte[16];
        if (element == 0 || !Native.ReadProcessMemory(this.handle, (IntPtr)(element + 0x10), header, (IntPtr)16, out var got) ||
            (long)got != 16)
        {
            return Array.Empty<ulong>();
        }

        var first = BitConverter.ToUInt64(header, 0);
        var end = BitConverter.ToUInt64(header, 8);
        if (end <= first || (end - first) % 8 != 0 || end - first > 8 * 1000) { return Array.Empty<ulong>(); }

        var raw = new byte[(int)(end - first)];
        if (!Native.ReadProcessMemory(this.handle, (IntPtr)first, raw, (IntPtr)raw.Length, out got) || (long)got != raw.Length)
        {
            return Array.Empty<ulong>();
        }

        return Enumerable.Range(0, raw.Length / 8).Select(i => BitConverter.ToUInt64(raw, i * 8)).ToList();
    }
}
