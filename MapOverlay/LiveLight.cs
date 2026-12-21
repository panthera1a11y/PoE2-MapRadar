using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>
/// Brightness and player light changed while the game runs. This WRITES to the game's memory, unlike the radar.
///
/// Each loaded area keeps its light settings in a block that carries a few constants at fixed places. Offsets are
/// from the player light's colour (found 21.12.2026): sun strength -936, player light strength -832, ambient
/// brightness -728. A game patch can move them; then nothing matches and nothing is written.
/// </summary>
internal static class LiveLight
{
    private const int Before = 936, Window = Before + 16;
    private const int Sun = -936, Lamp = -832, Ambient = -728;

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(IntPtr process, IntPtr at, byte[] buffer, nint size, out nint read);
    [DllImport("kernel32.dll")] private static extern bool WriteProcessMemory(IntPtr process, IntPtr at, byte[] buffer, nint size, out nint written);
    [DllImport("kernel32.dll")] private static extern nint VirtualQueryEx(IntPtr process, IntPtr at, out Region info, nint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Region
    {
        public IntPtr Base, AllocationBase;
        public uint AllocationProtect;
        public ushort Partition;
        public nint Size;
        public uint State, Protect, Type;
    }

    private static readonly object Gate = new();
    private static readonly AutoResetEvent Changed = new(false);

    /// <summary>Value address -> the game's own value and what we last put there.</summary>
    private static readonly Dictionary<long, (float Own, float Put)> Values = new();

    private static List<long> blocks = new();
    private static IntPtr handle;
    private static int pid;
    private static float brightness = 1, playerLight = 1;
    private static bool started;

    private static string Saved => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "live-light.txt");

    /// <summary>1 is the game's own, 5 the most.</summary>
    public static float Brightness { get => brightness; set => Set(ref brightness, value); }

    /// <summary>1 is the game's own, 5 the most.</summary>
    public static float PlayerLight { get => playerLight; set => Set(ref playerLight, value); }

    private static void Set(ref float field, float value)
    {
        field = Math.Clamp(value, 1, 5);
        Directory.CreateDirectory(Path.GetDirectoryName(Saved)!);
        File.WriteAllText(Saved, FormattableString.Invariant($"{brightness};{playerLight}"));
        Changed.Set();
    }

    /// <summary>The game is running but will not let this process write to it: it takes administrator rights.</summary>
    public static bool Refused { get; private set; }

    public static void Start()
    {
        if (started) { return; }
        started = true;
        var parts = File.Exists(Saved) ? File.ReadAllText(Saved).Split(';') : [];
        if (parts.Length == 2 && float.TryParse(parts[0], CultureInfo.InvariantCulture, out var b) &&
            float.TryParse(parts[1], CultureInfo.InvariantCulture, out var l))
        {
            (brightness, playerLight) = (Math.Clamp(b, 1, 5), Math.Clamp(l, 1, 5));
        }

        Application.ApplicationExit += (_, _) => Stop();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();
        new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "live light" }.Start();
    }

    private static void Run()
    {
        var nextSearch = 0L;
        var quickSearches = 0;
        var wasLoading = false;
        while (true)
        {
            Changed.WaitOne(250);
            try
            {
                var active = brightness > 1 || playerLight > 1;
                if (!active && Values.Count == 0) { continue; }
                if (!Attach()) { continue; }

                var loading = GameLog.Loading;
                if (wasLoading && !loading) { (nextSearch, quickSearches) = (0, 3); } // a new area brings new blocks
                wasLoading = loading;

                var now = Environment.TickCount64;
                if (active && !loading && now >= nextSearch)
                {
                    var found = Search();
                    lock (Gate) { blocks = found; }
                    nextSearch = Environment.TickCount64 + (quickSearches-- > 0 || found.Count == 0 ? 5_000 : 45_000);
                }

                Write(brightness, playerLight);
            }
            catch (Exception e)
            {
                CrashLog.Write("live light", e);
                Thread.Sleep(5_000);
            }
        }
    }

    private static bool Attach()
    {
        var game = Process.GetProcessesByName("PathOfExileSteam").Concat(Process.GetProcessesByName("PathOfExile")).FirstOrDefault();
        lock (Gate)
        {
            if (game?.Id == pid && handle != IntPtr.Zero) { return true; }
            if (handle != IntPtr.Zero) { CloseHandle(handle); }
            handle = IntPtr.Zero;
            blocks = new();
            Values.Clear(); // another run of the game: its memory starts clean
            pid = game?.Id ?? 0;
            if (game is not null) { handle = OpenProcess(0x0438, false, pid); } // query, read, write
            if (game is not null && handle == IntPtr.Zero && !Refused) { CrashLog.Write("live light: the game refused write access", null); }
            Refused = game is not null && handle == IntPtr.Zero;
            return handle != IntPtr.Zero;
        }
    }

    /// <summary>True when the bytes before and after a would-be colour are those of a light block with sane numbers.</summary>
    private static bool IsBlock(ReadOnlySpan<byte> window)
    {
        var u = MemoryMarshal.Cast<byte, uint>(window);
        var f = MemoryMarshal.Cast<byte, float>(window);
        const int c = Before / 4;
        static bool Sane(float v) => v >= 0 && v <= 100;
        return u[c - 22] == BitConverter.SingleToUInt32Bits(0.35f) && u[c - 20] == BitConverter.SingleToUInt32Bits(0.18f) &&
               u[c - 10] == BitConverter.SingleToUInt32Bits(0.08f) && u[c + 3] <= 1 &&
               Sane(f[c + (Sun / 4)]) && Sane(f[c + (Lamp / 4)]) && Sane(f[c + (Ambient / 4)]);
    }

    private static List<long> Search()
    {
        var found = new List<long>();
        var buffer = new byte[1 << 22];
        long address = 0;
        while (VirtualQueryEx(handle, (IntPtr)address, out var region, Marshal.SizeOf<Region>()) != 0)
        {
            var end = (long)region.Base + region.Size;
            if (region.State == 0x1000 && region.Protect == 0x04) // committed, plain read-write data
            {
                for (var at = (long)region.Base; at < end; at += buffer.Length - Window)
                {
                    var want = (nint)Math.Min(buffer.Length, end - at);
                    if (!ReadProcessMemory(handle, (IntPtr)at, buffer, want, out var got) || got < Window) { break; }
                    Scan(buffer.AsSpan(0, (int)got), at, found);
                }
            }

            address = end;
        }

        return found;
    }

    private static void Scan(ReadOnlySpan<byte> data, long at, List<long> found)
    {
        var u = MemoryMarshal.Cast<byte, uint>(data);
        var marker = BitConverter.SingleToUInt32Bits(0.35f);
        for (var i = Before / 4; i + 4 <= u.Length; i++)
        {
            if (u[i - 22] == marker && IsBlock(data.Slice((i * 4) - Before, Window))) { found.Add(at + (i * 4L)); }
        }
    }

    private static void Write(float bright, float lamp)
    {
        lock (Gate)
        {
            var window = new byte[Window];
            var gone = new List<long>();
            foreach (var block in blocks)
            {
                // Checked again before every write: the game may have freed the block and used the memory for something else.
                if (!ReadProcessMemory(handle, (IntPtr)(block - Before), window, Window, out var got) || got != Window || !IsBlock(window))
                {
                    gone.Add(block);
                    continue;
                }

                // Ambient light does most of the lifting; the sun a quarter as much, or bright ground burns out.
                Put(block + Ambient, BitConverter.ToSingle(window, Before + Ambient), bright);
                Put(block + Sun, BitConverter.ToSingle(window, Before + Sun), 1 + ((bright - 1) * 0.25f));
                Put(block + Lamp, BitConverter.ToSingle(window, Before + Lamp), lamp);
            }

            foreach (var block in gone)
            {
                blocks.Remove(block);
                Values.Remove(block + Ambient);
                Values.Remove(block + Sun);
                Values.Remove(block + Lamp);
            }

            if (bright <= 1 && lamp <= 1) { Values.Clear(); } // all back to the game's own
        }
    }

    private static void Put(long at, float current, float factor)
    {
        // What is there is the game's own value unless it is exactly what we wrote.
        var own = Values.TryGetValue(at, out var v) && v.Put == current ? v.Own : current;
        var wanted = own * factor;
        if (wanted != current) { WriteProcessMemory(handle, (IntPtr)at, BitConverter.GetBytes(wanted), 4, out _); }
        Values[at] = (own, wanted);
    }

    private static void Stop()
    {
        if (handle != IntPtr.Zero) { Write(1, 1); }
    }
}
