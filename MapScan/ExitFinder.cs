namespace Poe2Map;

/// <summary>
///     Alanin cikislarini bulur: AreaTransition bileseni olan varliklar.
///
///     16.09.2026'da Valley of the Titans'ta olculdu (MapScan exits):
///       - Gercek gecis kapilari (AncientSeal1/2/3Portal) AreaTransition tasiyor; kapi
///         gibi gorunen ama gecis olmayanlarda (titan heykelleri, kamera nesneleri) yok.
///         Bu yuzden ayrac yol adi degil, bilesen.
///       - Statik nesneler alanin TAMAMI icin yuklu: 4410 varligin 3981'i haritaya
///         dagilmis sus nesnesi ve cogu uyuyan listede; 2978 birim uzaktaki kontrol
///         noktasi bile listede. Kapilar da statik oldugu icin uyuyan listedeki
///         konumlari bayat degil - iki liste de okunuyor.
/// </summary>
internal static class ExitFinder
{
    internal readonly record struct Exit(uint Id, string Name, float X, float Y)
    {
        /// <summary>A fixed door of the area, worth remembering after it unloads.</summary>
        internal bool Lasting { get; init; }
    }

    /// <summary>
    ///     Iki listedeki cikislari ve kapilari dondurur. Kapilar yol bulma icin: zeminde
    ///     kapali gorunen ama acilan gecitler (Radar'daki gibi TriggerableBlockage bileseni
    ///     ya da yolunda "Door" gecen varliklar). Onlar olmadan yol kapali kapinin
    ///     etrafindan dolasiyor. Yol ve bilesenler cache'ten geliyor; bir alan binlerce
    ///     varlik iceriyor, her taramada hepsini yeniden okumak bosa.
    /// </summary>
    internal static List<Exit> Find(
        IntPtr h, ulong area, Dictionary<(uint, ulong), EntityReader.EntityInfo?> cache,
        List<(float X, float Y)>? doors = null)
    {
        var exits = new List<Exit>();
        var shut = new HashSet<uint>(); // doors that cannot be clicked

        foreach (var offset in new[] { EntityReader.AwakeMap, EntityReader.SleepingMap })
        {
            if (EntityReader.ReadMapHeader(h, area + offset) is not { } map) { continue; }

            foreach (var (id, entity) in EntityReader.WalkMap(h, map, 20000))
            {
                var key = (id, entity);
                if (!cache.TryGetValue(key, out var info))
                {
                    info = EntityReader.ReadInfo(h, entity);
                    cache[key] = info;
                }

                if (info is null) { continue; }

                var isExit = info.Components.ContainsKey("AreaTransition");
                var isDoor = doors is not null &&
                             (info.Components.ContainsKey("TriggerableBlockage") ||
                              info.Path.Contains("Door", StringComparison.OrdinalIgnoreCase));
                if (!isExit && !isDoor) { continue; }

                if (!info.Components.TryGetValue("Render", out var render)) { continue; }
                if (!EntityReader.OwnedBy(h, render, entity)) { continue; }
                if (LocalPlayer.ReadPosition(h, render) is not { } p) { continue; }

                if (isDoor) { doors!.Add((p.X, p.Y)); }
                if (isExit)
                {
                    var name = Destination(h, info.Components["AreaTransition"]) ?? ShortName(info.Path);
                    if (!EntityReader.Targetable(h, info)) { shut.Add(id); }
                    exits.Add(new Exit(id, name, p.X, p.Y) { Lasting = info.Path.Contains("AreaTransition", StringComparison.Ordinal) });
                }
            }
        }

        // Ayni kapi iki listede birden gorunebilir; varlik numarasiyla tekillestiriyoruz.
        var all = exits.GroupBy(e => e.Id).Select(g => g.First()).ToList();

        // Spare copies of a door are dropped where a working one leads to the same place. A shut door on its own
        // stays: it may open later (a boss's way out).
        var open = all.Where(e => !shut.Contains(e.Id)).Select(e => e.Name).ToHashSet();
        return all.Where(e => !shut.Contains(e.Id) || !open.Contains(e.Name)).ToList();
    }

    /// <summary>Where the AreaTransition component keeps the WorldAreas row it leads to; the row holds id, then name.</summary>
    private const ulong TransitionArea = 0x48;
    private const ulong AreaRowName = 0x8;

    /// <summary>The name of the area a door leads to, as the game shows it; null when it cannot be read.</summary>
    private static string? Destination(IntPtr h, ulong transition)
    {
        var bytes = new byte[96];
        ulong Follow(ulong address)
        {
            var pointer = new byte[8];
            if (!EntityReader.Read(h, address, pointer)) { return 0; }
            var value = BitConverter.ToUInt64(pointer);
            return value is > 0x10000 and < 0x7FFFFFFF0000 ? value : 0;
        }

        var row = Follow(transition + TransitionArea);
        var text = row == 0 ? 0 : Follow(row + AreaRowName);
        if (text == 0 || !EntityReader.Read(h, text, bytes)) { return null; }

        var name = System.Text.Encoding.Unicode.GetString(bytes);
        var end = name.IndexOf('\0');
        if (end < 2) { return null; }

        name = name[..end];
        return name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '\'' or '-' or ',' or ':' or '.') ? name : null;
    }

    /// <summary>"Metadata/Terrain/.../AncientSeal1Portal" -> "AncientSeal1Portal".</summary>
    private static string ShortName(string path)
    {
        var at = path.LastIndexOf('/');
        return at >= 0 && at < path.Length - 1 ? path[(at + 1)..] : path;
    }
}
