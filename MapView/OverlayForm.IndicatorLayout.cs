namespace Poe2Map;

/// <summary>
///     Where the off-screen orbs sit. They all live on one closed track round the screen (stepping up over the two
///     interface corners), so each one's place is a single number. That number follows the direction to the thing
///     without jumps; orbs that would overlap slide apart along the track, keeping their order.
/// </summary>
internal sealed partial class OverlayForm
{
    private const float MergeWithin = 200f;  // same name this close on the track: one orb ...
    private const float MergeUntil = 320f;   // ... and it stays one until this far apart
    private const float SwapBeyond = 24f;    // two orbs change places only once their targets differ by this much

    /// <summary>What the layout remembers between frames, so it does not change its mind over small differences.</summary>
    private sealed class OrbMemory
    {
        internal List<long> Order = new();
        internal Dictionary<long, long> LeaderOf = new();
    }

    private readonly OrbMemory orbMemory = new();

    /// <summary>One orb to place: Target is its place on the track, Along / Across its room on a flat / upright stretch.</summary>
    private sealed class Orb
    {
        internal long Key;
        internal string Name = "";
        internal float Cells, Target, At, Wide, Tall;
        internal int Count = 1;
        internal Color Colour;
    }

    private sealed class Track
    {
        // Clockwise from the top left. Inward is the side the label goes on.
        private readonly PointF[] points;
        private static readonly PointF[] Inward = { new(0, 1), new(-1, 0), new(0, -1), new(0, -1), new(0, -1), new(0, -1), new(0, -1), new(1, 0) };

        // How much of an orb's room along each stretch is its width (1) or its height (0). On the two ramps the
        // neighbours are also apart sideways, but need twice the run for the same height.
        private static readonly float[] AlongRoom = { 1, 0, 1, 0, 1, 0, 1, 0 };
        private static readonly float[] HeightRuns = { 1, 1, 1, 1.9f, 1, 1.9f, 1, 1 };
        private readonly float[] starts = new float[9];

        internal Track(Size client)
        {
            var k = client.Height / 1080f;
            var area = RectangleF.FromLTRB(34 * k, 34 * k, client.Width - (34 * k), client.Height - (40 * k));
            var (life, skills) = HudCorners(client);
            var ramp = area.Bottom - life.Top; // 45 degrees down from each corner to the bottom edge
            this.points = new PointF[]
            {
                new(area.Left, area.Top), new(area.Right, area.Top), new(area.Right, skills.Top), new(skills.Left, skills.Top),
                new(skills.Left - ramp, area.Bottom), new(life.Right + ramp, area.Bottom), new(life.Right, life.Top), new(area.Left, life.Top),
            };

            for (var i = 0; i < 8; i++)
            {
                var (a, b) = (this.points[i], this.points[(i + 1) % 8]);
                this.starts[i + 1] = this.starts[i] + MathF.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));
            }
        }

        internal float Length => this.starts[8];

        private int Segment(float s)
        {
            var i = 0;
            while (i < 7 && s >= this.starts[i + 1]) { i++; }
            return i;
        }

        /// <summary>
        ///     The room an orb takes along the track here. Averaged over a stretch, so it changes gradually where
        ///     the track turns a corner.
        /// </summary>
        internal float Room(float s, float wide, float tall)
        {
            var sum = 0f;
            for (var i = -10; i <= 10; i++)
            {
                var part = this.Segment(this.Wrap(s + (i * 8)));
                sum += AlongRoom[part] == 1 ? wide : tall * HeightRuns[part];
            }

            return sum / 21f;
        }

        internal float Wrap(float s) => ((s % this.Length) + this.Length) % this.Length;

        internal (PointF Spot, PointF Inward) Point(float s)
        {
            s = this.Wrap(s);
            var i = this.Segment(s);
            var (a, b) = (this.points[i], this.points[(i + 1) % 8]);
            var t = (s - this.starts[i]) / Math.Max(1f, this.starts[i + 1] - this.starts[i]);
            return (new PointF(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t)), Inward[i]);
        }

        /// <summary>The place on the track where a ray from the character in this direction first meets it.</summary>
        internal float Toward(PointF from, float dx, float dy)
        {
            float best = float.MaxValue, at = 0;
            for (var i = 0; i < 8; i++)
            {
                var (a, b) = (this.points[i], this.points[(i + 1) % 8]);
                float ex = b.X - a.X, ey = b.Y - a.Y;
                var cross = (dx * ey) - (dy * ex);
                if (MathF.Abs(cross) < 1e-6f) { continue; }

                var ray = (((a.X - from.X) * ey) - ((a.Y - from.Y) * ex)) / cross;
                var along = (((a.X - from.X) * dy) - ((a.Y - from.Y) * dx)) / cross;
                if (ray >= 0 && ray < best && along >= -0.001f && along <= 1.001f)
                {
                    (best, at) = (ray, this.starts[i] + (Math.Clamp(along, 0, 1) * (this.starts[i + 1] - this.starts[i])));
                }
            }

            return this.Wrap(at);
        }

        internal float Apart(float a, float b)
        {
            var d = MathF.Abs(a - b);
            return Math.Min(d, this.Length - d);
        }
    }

    /// <summary>Merges same-named neighbours, then sets At for every orb that is left.</summary>
    private static List<Orb> ArrangeOrbs(Track track, List<Orb> orbs, OrbMemory memory)
    {
        // Merge, the ones that led last frame first, so a group keeps its leader while it holds together.
        var led = memory.LeaderOf.Values.ToHashSet();
        var leaders = new List<Orb>();
        var leaderOf = new Dictionary<long, long>();
        foreach (var orb in orbs.OrderByDescending(o => led.Contains(o.Key)).ThenBy(o => o.Key))
        {
            var home = leaders.FirstOrDefault(l => l.Name == orb.Name && track.Apart(l.Target, orb.Target) <=
                (memory.LeaderOf.TryGetValue(orb.Key, out var was) && was == l.Key ? MergeUntil : MergeWithin));
            if (home is null) { leaders.Add(orb); continue; }

            home.Count++;
            home.Cells = Math.Min(home.Cells, orb.Cells); // the distance shown is to the nearest of them
            leaderOf[orb.Key] = home.Key;
        }

        memory.LeaderOf = leaderOf;
        if (leaders.Count == 0) { return leaders; }

        // Cut the track open in the widest empty stretch, so nothing sits on the join.
        var sorted = leaders.Select(o => o.Target).OrderBy(t => t).ToList();
        float cut = 0, widest = -1;
        for (var i = 0; i < sorted.Count; i++)
        {
            var next = i + 1 < sorted.Count ? sorted[i + 1] : sorted[0] + track.Length;
            if (next - sorted[i] > widest) { (widest, cut) = (next - sorted[i], (sorted[i] + next) / 2); }
        }

        float From(Orb o) => track.Wrap(o.Target - cut);

        // Last frame's order, newcomers in by place; neighbours swap only when clearly the wrong way round.
        var rank = memory.Order.Select((key, i) => (key, i)).ToDictionary(p => p.key, p => p.i);
        var row = leaders.Where(o => rank.ContainsKey(o.Key)).OrderBy(o => rank[o.Key]).ToList();
        foreach (var orb in leaders.Where(o => !rank.ContainsKey(o.Key)).OrderBy(From))
        {
            var i = row.FindIndex(o => From(o) > From(orb));
            row.Insert(i < 0 ? row.Count : i, orb);
        }

        for (var swapped = true; swapped;)
        {
            swapped = false;
            for (var i = 0; i + 1 < row.Count; i++)
            {
                if (From(row[i]) - From(row[i + 1]) <= SwapBeyond) { continue; }
                (row[i], row[i + 1]) = (row[i + 1], row[i]);
                swapped = true;
            }
        }

        memory.Order = row.Select(o => o.Key).ToList();

        // Nearest places to the targets that keep the order and the room between: overlapping runs share one
        // centre (pool adjacent violators, on the targets less the room taken up before each).
        var offsets = new float[row.Count];
        float Room(Orb o) => track.Room(o.Target, o.Wide, o.Tall);
        for (var i = 1; i < row.Count; i++) { offsets[i] = offsets[i - 1] + ((Room(row[i - 1]) + Room(row[i])) / 2); }

        var runs = new List<(float Sum, int Count)>();
        for (var i = 0; i < row.Count; i++)
        {
            (float Sum, int Count) run = (From(row[i]) - offsets[i], 1);
            while (runs.Count > 0 && runs[^1].Sum / runs[^1].Count >= run.Sum / run.Count)
            {
                run = (run.Sum + runs[^1].Sum, run.Count + runs[^1].Count);
                runs.RemoveAt(runs.Count - 1);
            }

            runs.Add(run);
        }

        var n = 0;
        foreach (var (sum, count) in runs)
        {
            for (var i = 0; i < count; i++, n++) { row[n].At = track.Wrap((sum / count) + offsets[n] + cut); }
        }

        return row;
    }
}
