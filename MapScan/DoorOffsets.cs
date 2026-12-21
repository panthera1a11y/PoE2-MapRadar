using System.Globalization;

namespace Poe2Map;

/// <summary>
///     Where the door really is inside a listed doorway structure. The exit list marks one floor tile, which can be
///     a couple of tiles short of the door; the door itself is only loaded when the player is near. Once it has been
///     seen, its place is kept relative to the structure (so it holds when the structure is rotated) and used for
///     the same doorway from then on, however far away.
/// </summary>
internal static class DoorOffsets
{
    /// <summary>The listed tile and the middle of the structure around it.</summary>
    internal readonly record struct Anchor(string Key, float X, float Y, float CenterX, float CenterY)
    {
        /// <summary>Unit vector from the listed tile to the middle; zero for a single tile, which has no direction.</summary>
        internal (float X, float Y) Axis
        {
            get
            {
                var (dx, dy) = (this.CenterX - this.X, this.CenterY - this.Y);
                var length = MathF.Sqrt((dx * dx) + (dy * dy));
                return length < 1 ? (0, 0) : (dx / length, dy / length);
            }
        }
    }

    private static readonly object Gate = new();
    private static Dictionary<string, (float Along, float Across)>? known;

    private static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "door-offsets.txt");

    internal static (float X, float Y) Estimate(Anchor a)
    {
        var (ux, uy) = a.Axis;
        lock (Gate)
        {
            if ((ux == 0 && uy == 0) || !Known.TryGetValue(a.Key, out var o)) { return (a.X, a.Y); }
            return (a.X + (ux * o.Along) - (uy * o.Across), a.Y + (uy * o.Along) + (ux * o.Across));
        }
    }

    internal static void Learn(Anchor a, float doorX, float doorY)
    {
        var (ux, uy) = a.Axis;
        if (ux == 0 && uy == 0) { return; }

        var (dx, dy) = (doorX - a.X, doorY - a.Y);
        var offset = (Along: MathF.Round((dx * ux) + (dy * uy)), Across: MathF.Round((dy * ux) - (dx * uy)));
        lock (Gate)
        {
            if (Known.TryGetValue(a.Key, out var old) && old == offset) { return; }
            Known[a.Key] = offset;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllLines(FilePath, Known.Select(k => string.Join('\t', k.Key,
                    k.Value.Along.ToString(CultureInfo.InvariantCulture), k.Value.Across.ToString(CultureInfo.InvariantCulture))));
            }
            catch (IOException)
            {
                // Not saved; still used until the radar closes.
            }
        }
    }

    private static Dictionary<string, (float Along, float Across)> Known
    {
        get
        {
            if (known is not null) { return known; }

            known = new(StringComparer.Ordinal);
            try
            {
                foreach (var line in File.Exists(FilePath) ? File.ReadAllLines(FilePath) : Array.Empty<string>())
                {
                    var p = line.Split('\t');
                    if (p.Length == 3 && float.TryParse(p[1], CultureInfo.InvariantCulture, out var along) &&
                        float.TryParse(p[2], CultureInfo.InvariantCulture, out var across))
                    {
                        known[p[0]] = (along, across);
                    }
                }
            }
            catch (IOException)
            {
                // Unreadable: start empty.
            }

            return known;
        }
    }
}
