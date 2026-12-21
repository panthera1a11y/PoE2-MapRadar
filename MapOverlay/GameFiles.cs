using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LibBundle3;
using LibBundle3.Records;
using FileRecord = LibBundle3.Records.FileRecord;
using GameIndex = LibBundle3.Index;

namespace Poe2Map;

[Flags]
internal enum Visuals
{
    None = 0, Fog = 1, Weather = 2, Shadows = 4, Bloom = 8, Ambient = 16, PostProcessing = 32,
}

/// <summary>
/// Removes visual effects and sets the camera zoom by editing the Steam game's own files (uses the AGPL LibGGPK3 libraries).
/// Original bundles are never written: changed files go into new "LibGGPK3" bundles and the index points at them,
/// so putting the original _.index.bin back undoes everything. The game must be closed.
/// The technique follows PoeFree (github.com/irandsj/PoeFree).
/// </summary>
internal static class GameFiles
{
    private const string ModFolder = "LibGGPK3";

    private static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map");
    private static string BackupIndex => Path.Combine(DataDir, "game-backup", "_.index.bin");
    private static string BackupHash => Path.Combine(DataDir, "game-backup", "patched.sha256");

    public static bool GameRunning => Process.GetProcesses().Any(p => p.ProcessName.StartsWith("PathOfExile", StringComparison.OrdinalIgnoreCase));

    private static string FolderFile => Path.Combine(DataDir, "gamepath.txt");

    /// <summary>Remembers a folder the user picked. False if it does not hold a Steam copy of the game.</summary>
    public static bool UseFolder(string folder)
    {
        if (!File.Exists(Path.Combine(folder, "Bundles2", "_.index.bin"))) { return false; }
        Directory.CreateDirectory(DataDir);
        File.WriteAllText(FolderFile, folder);
        return true;
    }

    public static string? FindIndex()
    {
        if (File.Exists(FolderFile))
        {
            var picked = Path.Combine(File.ReadAllText(FolderFile).Trim(), "Bundles2", "_.index.bin");
            if (File.Exists(picked)) { return picked; }
        }

        const string tail = @"steamapps\common\Path of Exile 2\Bundles2\_.index.bin";
        var libraries = new List<string>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            libraries.Add(Path.Combine(drive.Name, "SteamLibrary"));
            libraries.Add(Path.Combine(drive.Name, @"Program Files (x86)\Steam"));
            libraries.Add(Path.Combine(drive.Name, "Steam"));
        }

        return libraries.Select(l => Path.Combine(l, tail)).FirstOrDefault(File.Exists);
    }

    /// <summary>True if the index points at bundles some tool added.</summary>
    public static bool IsModified(string indexPath)
    {
        LoadOodle();
        using var factory = new Factory(Path.GetDirectoryName(indexPath)!);
        using var index = new GameIndex(new MemoryStream(ReadShared(indexPath), false), false, false, factory);
        return index.Bundles.ToArray().Any(b => IsModBundle(b.Path));
    }

    /// <param name="zoom">Camera distance, 1 = the game's own.</param>
    public static async Task Apply(string indexPath, Visuals remove, decimal zoom, Action<string> log)
    {
        if (remove == Visuals.None && zoom <= 1) { await Restore(indexPath, log); return; }
        ThrowIfRunning();
        await Restore(indexPath, log);

        Directory.CreateDirectory(Path.GetDirectoryName(BackupIndex)!);
        File.Copy(indexPath, BackupIndex, true);

        log("Reading the game's file list...");
        try
        {
            using (var factory = new Factory(Path.GetDirectoryName(indexPath)!))
            using (var stream = new FileStream(indexPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            using (var index = new GameIndex(stream, false, false, factory))
            {
                index.ParsePaths();
                var targets = Select(index, remove, zoom);
                log($"Changing {targets.Count} files...");
                var changed = 0;
                var zoomed = false;
                GameIndex.Extract(targets, (record, content) =>
                {
                    if (content is { } data && Transform(record.Path, data.Span, remove, zoom) is { } result)
                    {
                        record.Write(result);
                        changed++;
                        zoomed |= IsCharacterFile(record.Path);
                    }

                    return false;
                });
                if (zoom > 1 && !zoomed) { throw new InvalidOperationException("The zoom found no character file to change. The game may have changed."); }
                if (changed == 0) { throw new InvalidOperationException("Nothing matched. The game may have changed its files."); }
                log($"Saving {changed} changed files...");
                index.Save();
            }

            File.WriteAllText(BackupHash, Hash(indexPath));
        }
        catch
        {
            File.Copy(BackupIndex, indexPath, true); // half written is worse than not applied
            throw;
        }
        finally
        {
            GC.Collect(); // the file list is several hundred MB
        }
    }

    /// <summary>Puts the original index back: from the backup if it still matches, otherwise from the game's patch server.</summary>
    public static async Task Restore(string indexPath, Action<string> log)
    {
        ThrowIfRunning();
        var bundles2 = Path.GetDirectoryName(indexPath)!;
        if (IsModified(indexPath))
        {
            byte[] original;
            if (File.Exists(BackupIndex) && File.Exists(BackupHash) && File.ReadAllText(BackupHash) == Hash(indexPath))
            {
                log("Restoring the backup...");
                original = File.ReadAllBytes(BackupIndex);
            }
            else
            {
                log("No backup for these files; downloading the original list from the game's patch server...");
                var cdn = await LibGGPK3.PatchClient.GetPatchCdnUrlAsync(LibGGPK3.PatchClient.ServerEndPoints.US2);
                using var http = new HttpClient { BaseAddress = new Uri(cdn) };
                original = await http.GetByteArrayAsync("Bundles2/_.index.bin");

                // Added bundles aside, the installed index lists the same bundles as the official one of its version.
                // (Not every listed bundle is on disk: console and Mac shaders are never installed.)
                if (!Bundles(original, bundles2).SetEquals(Bundles(ReadShared(indexPath), bundles2)))
                {
                    throw new InvalidOperationException("Your game is not up to date. Use Steam's \"Verify integrity of game files\", then try again.");
                }
            }

            File.WriteAllBytes(indexPath + ".tmp", original);
            File.Move(indexPath + ".tmp", indexPath, true);
        }

        var mods = Path.Combine(bundles2, ModFolder);
        if (Directory.Exists(mods))
        {
            foreach (var bundle in Directory.GetFiles(mods, "*.bundle.bin")) { File.Delete(bundle); }
        }
    }

    /// <summary>The game's own bundles an index lists, with their sizes.</summary>
    private static HashSet<(string, int)> Bundles(byte[] rawIndex, string bundles2)
    {
        using var factory = new Factory(bundles2);
        using var index = new GameIndex(new MemoryStream(rawIndex, false), false, false, factory);
        return index.Bundles.ToArray().Where(b => !IsModBundle(b.Path)).Select(b => (b.Path, b.UncompressedSize)).ToHashSet();
    }

    /// <summary>How many files a selection would change, without writing anything.</summary>
    public static int Preview(string indexPath, Visuals remove, decimal zoom)
    {
        LoadOodle();
        using var factory = new Factory(Path.GetDirectoryName(indexPath)!);
        using var stream = new FileStream(indexPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var index = new GameIndex(stream, false, false, factory);
        index.ParsePaths();
        var changed = 0;
        GameIndex.Extract(Select(index, remove, zoom), (record, content) =>
        {
            if (content is { } data && Transform(record.Path, data.Span, remove, zoom) is not null) { changed++; }
            return false;
        });
        return changed;
    }

    private static List<FileRecord> Select(GameIndex index, Visuals remove, decimal zoom) =>
        index.Files.Values.Where(f => f.Path is { } path && (Wanted(path, remove) || (zoom > 1 && (MayMoveCamera(path) || IsAreaSettings(path))))).ToList();

    private static bool IsAreaSettings(string path) =>
        path.StartsWith("metadata/environmentsettings/", StringComparison.Ordinal) && path.EndsWith(".env", StringComparison.Ordinal);

    /// <summary>
    /// Each area says how far the camera draws (far_plane). Zooming moves the camera back, so without moving this too
    /// the far ground is cut away.
    /// </summary>
    private static string DrawFurther(string text, decimal zoom) =>
        Regex.Replace(text, "(\"far_plane(?:_zoomed)?\"\\s*:\\s*)([0-9]+(?:\\.[0-9]+)?)", m =>
        {
            var far = decimal.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) * zoom * 1.3m;
            return m.Groups[1].Value + far.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        });

    private static readonly string[] CameraFolders =
        ["characters", "miscellaneousobjects", "monsters", "npc", "questobjects", "terrain", "chests", "effects"];

    private static bool MayMoveCamera(string path) =>
        (path.EndsWith(".ot", StringComparison.Ordinal) || path.EndsWith(".otc", StringComparison.Ordinal)) &&
        CameraFolders.Any(f => path.StartsWith($"metadata/{f}/", StringComparison.Ordinal));

    private static bool IsCharacterFile(string path) =>
        Regex.IsMatch(path, @"^metadata/characters/(character|[a-z]+/[a-z]+)\.ot$");

    private const string CameraCalls =
        "CreateCameraZoomNode|ClearCameraZoomNodes|ClearCameraZoomNode|CreateCameraLookAtNode|CreateCameraPanNode|" +
        "ClearCameraPanNodes|ClearCameraPanNode|CreateCameraRotationNode|ClearCameraRotationNode|RemoveCustomCameraSpeed|SetCustomCameraSpeed";

    /// <summary>Takes out the game's own scripted camera moves (bosses, doors), then gives the player the chosen distance.</summary>
    private static string Camera(string path, string text, decimal zoom)
    {
        // Only the call goes, never its line: an emptied handler is still valid script.
        var result = Regex.Replace(text,
            $@"\b(?:this\.|parent\.|camera_controller\.)?(?:{CameraCalls})\s*\((?:[^()]|\([^()]*\))*\)\s*;?", "");
        if (!IsCharacterFile(path)) { return result; }

        for (var i = 0; i < result.Length; i++)
        {
            var skipped = Skip(result, i);
            if (skipped != i) { i = skipped; continue; }
            if (result[i] != '{') { continue; }
            var close = MatchingBrace(result, i);
            if (close < 0) { break; }
            if (result[..i].TrimEnd().EndsWith("Positioned", StringComparison.Ordinal))
            {
                var level = zoom.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);
                return result.Insert(close, $"\ton_initial_position_set = {{ CreateCameraZoomNode(5000.0, 5000.0, {level}); }}\r\n");
            }

            i = close; // only blocks at the top level count
        }

        return result;
    }

    private static bool Wanted(string path, Visuals remove)
    {
        if (path.StartsWith("metadata/environmentsettings/", StringComparison.Ordinal))
        {
            return path.EndsWith(".env", StringComparison.Ordinal) && (remove & ~Visuals.Bloom) != 0;
        }

        if (path == "shaders/bloomgather.hlsl") { return remove.HasFlag(Visuals.Bloom); }

        if (!(path.EndsWith(".ao", StringComparison.Ordinal) || path.EndsWith(".aoc", StringComparison.Ordinal) ||
              path.EndsWith(".pet", StringComparison.Ordinal) || path.EndsWith(".trl", StringComparison.Ordinal)))
        {
            return false;
        }

        if (path.StartsWith("metadata/effects/weather_attachments/", StringComparison.Ordinal)) { return remove.HasFlag(Visuals.Weather); }
        if (path.StartsWith("metadata/effects/environment/", StringComparison.Ordinal)) { return remove.HasFlag(Visuals.Ambient); }
        return remove.HasFlag(Visuals.Ambient) &&
               (path.StartsWith("metadata/particles/enviro_effects/", StringComparison.Ordinal) ||
                path.StartsWith("metadata/particles/environment_effects/", StringComparison.Ordinal));
    }

    /// <summary>The new bytes of a file, or null when nothing in it changes.</summary>
    private static byte[]? Transform(string path, ReadOnlySpan<byte> data, Visuals remove, decimal zoom)
    {
        // Game scripts are UTF-16 with a byte order mark, shaders plain UTF-8; write back what was read.
        var utf16 = data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE;
        var bom = utf16 ? 2 : data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
        if (bom == 0) { utf16 = data.Length >= 2 && data[1] == 0; }
        Encoding encoding = utf16 ? new UnicodeEncoding(false, false) : new UTF8Encoding(false);
        var text = encoding.GetString(data[bom..]);
        var result = text;

        if (path.EndsWith(".env", StringComparison.Ordinal))
        {
            var keys = new List<string>();
            if (remove.HasFlag(Visuals.Fog)) { keys.Add("fog"); keys.Add("screenspace_fog"); }
            if (remove.HasFlag(Visuals.Weather)) { keys.Add("area"); }
            if (remove.HasFlag(Visuals.Ambient)) { keys.Add("effect_spawner"); }
            if (remove.HasFlag(Visuals.PostProcessing)) { keys.Add("post_processing"); }

            // A renamed section is one the game no longer finds, and the file stays valid.
            foreach (var key in keys)
            {
                result = Regex.Replace(result, $"\"{key}\"(\\s*:)", m => $"\"x{key[1..]}\"{m.Groups[1].Value}");
            }

            if (zoom > 1) { result = DrawFurther(result, zoom); }
            if (remove.HasFlag(Visuals.Shadows)) { result = Regex.Replace(result, "(\"shadows_enabled\"\\s*:\\s*)true", "${1}false"); }
        }
        else if (path.EndsWith(".hlsl", StringComparison.Ordinal))
        {
            var at = result.IndexOf("float4 BloomGather(", StringComparison.Ordinal);
            var open = at < 0 ? -1 : result.IndexOf('{', at);
            var close = open < 0 ? -1 : MatchingBrace(result, open);
            if (close >= 0) { result = result[..open] + "{\n\treturn 0;\n}" + result[(close + 1)..]; }
        }
        else if (path.EndsWith(".pet", StringComparison.Ordinal))
        {
            if (result.Trim() != "0") { result = "0"; } // zero emitters: the effect exists and draws nothing
        }
        else if (path.EndsWith(".trl", StringComparison.Ordinal))
        {
            result = Regex.Replace(result, @"\A[ \t]*[1-9][0-9]*[ \t]*(?=\r|\n|\z)", "0");
        }
        else if (path.EndsWith(".ot", StringComparison.Ordinal) || path.EndsWith(".otc", StringComparison.Ordinal))
        {
            result = Camera(path, result, zoom);
        }
        else
        {
            result = EmptyComponents(result);
        }

        if (result == text) { return null; }
        var body = encoding.GetBytes(result);
        var bytes = new byte[bom + body.Length];
        data[..bom].CopyTo(bytes);
        body.CopyTo(bytes, bom);
        return bytes;
    }

    private static readonly string[] Components =
        ["ParticleEffects", "Lights", "TrailsEffects", "SkinMesh", "FixedMesh", "AnimatedRender", "WindEvents"];

    /// <summary>Turns "Lights { ... }" and its kind into "Lights {}": the object stays, it just shows nothing.</summary>
    private static string EmptyComponents(string text)
    {
        var output = new StringBuilder(text.Length);
        var copied = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var skipped = Skip(text, i);
            if (skipped != i) { i = skipped; continue; }
            if (!char.IsLetter(text[i]) || (i > 0 && (char.IsLetterOrDigit(text[i - 1]) || text[i - 1] is '_' or '.'))) { continue; }

            var end = i;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_')) { end++; }
            var open = end;
            while (open < text.Length && char.IsWhiteSpace(text[open])) { open++; }
            var name = text[i..end];
            i = end - 1;
            if (open >= text.Length || text[open] != '{' || !Components.Contains(name)) { continue; }

            var close = MatchingBrace(text, open);
            if (close < 0) { break; }
            i = close;
            if (string.IsNullOrWhiteSpace(text[(open + 1)..close])) { continue; }
            output.Append(text, copied, open - copied).Append("{}");
            copied = close + 1;
        }

        return copied == 0 ? text : output.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>The last index of the string or comment starting at i, or i if neither starts there.</summary>
    private static int Skip(string text, int i)
    {
        var c = text[i];
        if (c is '"' or '\'')
        {
            for (var j = i + 1; j < text.Length; j++)
            {
                if (text[j] == '\\') { j++; }
                else if (text[j] == c) { return j; }
            }

            return text.Length - 1;
        }

        if (c != '/' || i + 1 >= text.Length || (text[i + 1] != '/' && text[i + 1] != '*')) { return i; }
        var line = text[i + 1] == '/';
        var found = text.IndexOf(line ? "\n" : "*/", i + 2, StringComparison.Ordinal);
        return found < 0 ? text.Length - 1 : found + (line ? 0 : 1);
    }

    private static int MatchingBrace(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            var skipped = Skip(text, i);
            if (skipped != i) { i = skipped; continue; }
            if (text[i] == '{') { depth++; }
            else if (text[i] == '}' && --depth == 0) { return i; }
        }

        return -1;
    }

    private static void ThrowIfRunning()
    {
        if (GameRunning) { throw new InvalidOperationException("Close Path of Exile 2 first."); }
    }

    private static bool IsModBundle(string path) =>
        path.StartsWith(ModFolder + "/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("PsCoreLib", StringComparison.OrdinalIgnoreCase);

    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(ReadShared(path)));

    // Not shipped with the app (it is proprietary). Fetched only when no installed game has it, and only this exact file.
    private const string OodlePackage = "https://github.com/aianlinb/LibGGPK3/releases/download/v2.7.5/VPatchGGPK3_win-x64.zip";
    private const string OodleSha256 = "4758C7901CBD68DF1848B7AFED48C1975AD59B509886C21B87C0E91D717446B5";

    public static async Task FetchOodle(Action<string> log)
    {
        var local = Path.Combine(DataDir, "oo2core.dll");
        if (File.Exists(local) || FindOodle() is not null) { return; }

        log("Downloading the decompression library (one time)...");
        using var http = new HttpClient();
        using var zip = new ZipArchive(new MemoryStream(await http.GetByteArrayAsync(OodlePackage)), ZipArchiveMode.Read);
        var entry = zip.GetEntry("win-x64/oo2core.dll") ?? throw new InvalidDataException("The downloaded package has no oo2core.dll.");
        using var content = new MemoryStream();
        using (var stream = entry.Open()) { await stream.CopyToAsync(content); }
        var bytes = content.ToArray();
        if (Convert.ToHexString(SHA256.HashData(bytes)) != OodleSha256)
        {
            throw new InvalidDataException("The downloaded library is not the expected file; it was not used.");
        }

        Directory.CreateDirectory(DataDir);
        await File.WriteAllBytesAsync(local, bytes);
    }

    private static nint oodle;
    private static bool resolverSet;

    /// <summary>The bundles are Oodle compressed. The library is proprietary, so use a copy some installed game ships.</summary>
    private static void LoadOodle()
    {
        if (resolverSet) { return; }
        var local = Path.Combine(DataDir, "oo2core.dll");
        if (!File.Exists(local))
        {
            var found = FindOodle() ?? throw new FileNotFoundException($"No oo2core_*_win64.dll found. Put a copy at {local}.");
            Directory.CreateDirectory(DataDir);
            File.Copy(found, local);
        }

        oodle = NativeLibrary.Load(local);
        NativeLibrary.SetDllImportResolver(typeof(LibBundle3.Oodle).Assembly,
            (name, _, _) => name.Equals("oo2core", StringComparison.OrdinalIgnoreCase) ? oodle : 0);
        resolverSet = true;
        LibBundle3.Oodle.Initialize(new LibBundle3.Oodle.Settings());
    }

    private static string? FindOodle()
    {
        var roots = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed)
            .SelectMany(d => new[] { "Games", @"SteamLibrary\steamapps\common", @"Program Files (x86)\Steam\steamapps\common", @"Program Files\Epic Games" }
                .Select(f => Path.Combine(d.Name, f)))
            .Where(Directory.Exists);
        var found = new List<(int Version, string Path)>();
        foreach (var game in roots.SelectMany(Children))
        {
            foreach (var folder in new[] { game, Path.Combine(game, @"Engine\Binaries\ThirdParty\Oodle") })
            {
                try
                {
                    if (!Directory.Exists(folder)) { continue; }
                    foreach (var file in Directory.EnumerateFiles(folder, "oo2core_*_win64.dll"))
                    {
                        if (int.TryParse(Path.GetFileName(file).Split('_')[1], out var version)) { found.Add((version, file)); }
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }

        return found.Where(f => f.Version >= 9).OrderByDescending(f => f.Version).Select(f => f.Path).FirstOrDefault();
    }

    /// <summary>A folder can exist and still not open (a dead junction, another account's library).</summary>
    private static string[] Children(string folder)
    {
        try { return Directory.GetDirectories(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Original bundles are only ever opened for reading; only the added ones can be written.</summary>
    private sealed class Factory(string folder) : IBundleFactory, IDisposable
    {
        public Bundle GetBundle(BundleRecord record)
        {
            var path = Path.Combine(folder, record.Path);
            var writable = IsModBundle(record.Path);
            return new Bundle(File.Open(path, FileMode.Open, writable ? FileAccess.ReadWrite : FileAccess.Read,
                writable ? FileShare.Read : FileShare.ReadWrite | FileShare.Delete), false, record);
        }

        public Stream CreateBundle(string bundlePath)
        {
            var path = Path.Combine(folder, bundlePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return File.Create(path);
        }

        public bool DeleteBundle(string bundlePath)
        {
            var path = Path.Combine(folder, bundlePath);
            if (!File.Exists(path)) { return false; }
            File.Delete(path);
            return true;
        }

        public void Dispose() { }
    }
}
