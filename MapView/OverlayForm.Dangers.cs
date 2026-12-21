using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Warnings drawn on the floor for things about to hurt (recorded at a boss 21.12.2026):
///     - volatiles, the orbs that burst after a second or so: a ring under each;
///     - attacks of unique enemies (bosses and field bosses): the game keeps what each is doing (the skill and the spot it is aimed
///       at) while it does it, so the spot is marked and named. How far an attack reaches is not stored there; the
///       sizes drawn are estimates.
/// </summary>
internal sealed partial class OverlayForm
{
    /// <summary>Set from the settings.</summary>
    internal bool DangerRings = true;

    private const float RingRadius = 80f; // world units: about twice the orb's own size
    private const int RingSides = 28;

    /// <summary>Render components of the volatiles seen at the last enemy scan.</summary>
    private volatile ulong[] dangers = Array.Empty<ulong>();

    private int groundEffectsNoted;

    /// <summary>Unique enemies (bosses, field bosses) at the last scan: their Render and Actor components.</summary>
    private volatile (ulong Render, ulong Actor)[] attackers = Array.Empty<(ulong, ulong)>();

    private const ulong ActionNow = 0x250, ActionOther = 0x260; // Actor component: the action being performed, or 0
    private const int ActionSkill = 0xD0;   // action record: the skill
    private const int ActionTarget = 0x178; // action record: aim point, two ints, in map cells
    private const float MaxAimCells = 150f;

    /// <summary>Skill address -> label; null for what needs no warning (ordinary hits, stance changes).</summary>
    private readonly Dictionary<ulong, (string Label, float Radius, bool Lane)?> attackNames = new();
    private static readonly Font AttackFont = new("Segoe UI", 10f, FontStyle.Bold);

    /// <summary>Where each enemy's current attack was aimed when it began, by its Actor component.</summary>
    private readonly Dictionary<ulong, (ulong Skill, float X, float Y, long Seen)> aims = new();

    private const long SameAttackMs = 400; // a gap shorter than this is still the same attack

    /// <summary>
    ///     The game goes on turning the aim after the player while some attacks play, but the warning has to stay
    ///     where the attack was first aimed, or there is nothing to step out of.
    /// </summary>
    private (float X, float Y) LockedAim(ulong actor, ulong skill, float x, float y)
    {
        var now = Environment.TickCount64;
        if (this.aims.TryGetValue(actor, out var aim) && aim.Skill == skill && now - aim.Seen < SameAttackMs) { (x, y) = (aim.X, aim.Y); }
        this.aims[actor] = (skill, x, y, now);
        return (x, y);
    }

    private ulong ReadPointer(ulong address)
    {
        var bytes = new byte[8];
        if (!EntityReader.Read(this.handle, address, bytes)) { return 0; }
        var value = BitConverter.ToUInt64(bytes);
        return value is > 0x10000 and < 0x7FFFFFFF0000 ? value : 0;
    }

    private (string Label, float Radius, bool Lane)? Attack(ulong skill)
    {
        if (this.attackNames.TryGetValue(skill, out var known)) { return known; }

        var bytes = new byte[128];
        var at = this.ReadPointer(this.ReadPointer(this.ReadPointer(skill + 0x58)));
        var id = at != 0 && EntityReader.Read(this.handle, at, bytes) ? System.Text.Encoding.Unicode.GetString(bytes).Split('\0')[0] : "";
        if (id.Length < 4) { return null; } // not readable this time: try again later

        (string, float, bool)? result =
            id.Contains("Melee", StringComparison.OrdinalIgnoreCase) || id.Contains("Stance", StringComparison.OrdinalIgnoreCase) ||
            id.Contains("FightStart", StringComparison.OrdinalIgnoreCase) ? null :
            id.Contains("Slam", StringComparison.OrdinalIgnoreCase) ? ("SLAM", 220f, true) :
            id.Contains("Cascade", StringComparison.OrdinalIgnoreCase) ? ("CASCADE", 150f, true) :
            id.Contains("Sweep", StringComparison.OrdinalIgnoreCase) ? ("SWEEP", 250f, true) :
            id.Contains("Screech", StringComparison.OrdinalIgnoreCase) ? ("SCREECH", 200f, false) :
            id.Contains("Volatile", StringComparison.OrdinalIgnoreCase) ? ("VOLATILES", 150f, false) :
            id.Contains("Projectile", StringComparison.OrdinalIgnoreCase) ? ("PROJECTILE", 80f, true) :
            ("ATTACK", 120f, false);

        CrashLog.Write($"attack seen: {id} -> {result?.Item1 ?? "no warning"}", null);
        return this.attackNames[skill] = result;
    }

    private static bool IsVolatile(string path) =>
        path.StartsWith("Metadata/Monsters/", StringComparison.Ordinal) &&
        path.Contains("Volatile", StringComparison.Ordinal) && !path.Contains("Spawner", StringComparison.Ordinal);

    /// <summary>The first few ground effects met are written to the log: their sizes are needed before they can be drawn.</summary>
    private void NoteGroundEffect(IntPtr h, EntityReader.EntityInfo info)
    {
        if (this.groundEffectsNoted >= 20 || !info.Components.TryGetValue("GroundEffect", out var effect) ||
            !info.Components.TryGetValue("Render", out var render))
        {
            return;
        }

        var place = new byte[24];
        var data = new byte[0x70];
        if (!EntityReader.Read(h, render + EntityReader.RenderPosition, place) || !EntityReader.Read(h, effect + 0x10, data)) { return; }

        this.groundEffectsNoted++;
        var numbers = string.Join(' ', Enumerable.Range(0, 6).Select(i => BitConverter.ToSingle(place, i * 4).ToString("0")));
        CrashLog.Write($"ground effect: place and bounds {numbers}; component {Convert.ToHexString(data)}", null);
    }

    private bool ShowDangers => this.DangerRings && (this.dangers.Length > 0 || this.attackers.Length > 0) && !this.userHidden && !this.panelCovers && !GameLog.Loading;

    private bool PaintDangers(Graphics g, PlayerPos player)
    {
        if (!this.ShowDangers || this.handle == IntPtr.Zero || this.Camera(player) is not { } camera) { return false; }

        var client = this.ClientSize;
        var place = new byte[12];
        var ring = new PointF[RingSides];
        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(Color.FromArgb(70, 255, 40, 30));
        using var edge = new Pen(Color.FromArgb(230, 255, 60, 40), 3f);
        var drew = false;

        foreach (var render in this.dangers)
        {
            if (!EntityReader.Read(this.handle, render + EntityReader.RenderPosition, place)) { continue; }

            var x = BitConverter.ToSingle(place, 0);
            var y = BitConverter.ToSingle(place, 4);
            if (!float.IsFinite(x + y) || x <= 0 || y <= 0) { continue; }

            var whole = true;
            for (var i = 0; i < RingSides && whole; i++)
            {
                var a = i * MathF.Tau / RingSides;
                var at = Project(camera, x + (RingRadius * MathF.Cos(a)), y + (RingRadius * MathF.Sin(a)), player.Z, client);
                whole = at is { } p && p.X > -300 && p.Y > -300 && p.X < client.Width + 300 && p.Y < client.Height + 300;
                if (whole) { ring[i] = at!.Value; }
            }

            if (!whole) { continue; }

            g.FillPolygon(fill, ring);
            g.DrawPolygon(edge, ring);
            var left = ring.Min(p => p.X);
            var top = ring.Min(p => p.Y);
            this.Touch(left, top, ring.Max(p => p.X) - left, ring.Max(p => p.Y) - top);
            drew = true;
        }

        drew |= this.PaintAttacks(g, camera, client, player.Z);
        g.Restore(saved);
        return drew;
    }

    /// <param name="floor">Height of the ground: the player's, as an enemy's own position can be well above it.</param>
    private bool PaintAttacks(Graphics g, float[] camera, Size client, float floor)
    {
        var place = new byte[12];
        var record = new byte[ActionTarget + 8];
        var drew = false;

        using var fill = new SolidBrush(Color.FromArgb(60, 255, 120, 0));
        using var edge = new Pen(Color.FromArgb(235, 255, 140, 0), 3f);
        using var shadow = new SolidBrush(Color.FromArgb(230, 20, 20, 20));
        using var text = new SolidBrush(Color.FromArgb(255, 255, 205, 80));

        bool Onto(float x, float y, float z, out PointF p)
        {
            var at = Project(camera, x, y, z, client);
            p = at ?? default;
            return at is not null && p.X > -600 && p.Y > -600 && p.X < client.Width + 600 && p.Y < client.Height + 600;
        }

        void Shape(PointF[] points)
        {
            g.FillPolygon(fill, points);
            g.DrawPolygon(edge, points);
            var left = points.Min(p => p.X);
            var top = points.Min(p => p.Y);
            this.Touch(left, top, points.Max(p => p.X) - left, points.Max(p => p.Y) - top);
        }

        foreach (var (render, actor) in this.attackers)
        {
            var action = this.ReadPointer(actor + ActionNow);
            if (action == 0) { action = this.ReadPointer(actor + ActionOther); }
            if (action == 0 || !EntityReader.Read(this.handle, action, record) ||
                !EntityReader.Read(this.handle, render + EntityReader.RenderPosition, place))
            {
                continue;
            }

            var skill = BitConverter.ToUInt64(record, ActionSkill);
            if (skill is <= 0x10000 or >= 0x7FFFFFFF0000 || this.Attack(skill) is not { } attack) { continue; }

            var x = BitConverter.ToSingle(place, 0);
            var y = BitConverter.ToSingle(place, 4);
            var z = floor;
            var (tx, ty) = this.LockedAim(actor, skill,
                (BitConverter.ToInt32(record, ActionTarget) + 0.5f) * PlayerPos.UnitsPerCell,
                (BitConverter.ToInt32(record, ActionTarget + 4) + 0.5f) * PlayerPos.UnitsPerCell);
            var (dx, dy) = (tx - x, ty - y);
            var length = MathF.Sqrt((dx * dx) + (dy * dy));
            if (!float.IsFinite(length) || length > MaxAimCells * PlayerPos.UnitsPerCell) { continue; }

            // From the enemy to where it is aiming.
            if (attack.Lane && length > attack.Radius)
            {
                var (sx, sy) = (-dy / length * attack.Radius * 0.6f, dx / length * attack.Radius * 0.6f);
                if (Onto(x + sx, y + sy, z, out var a) && Onto(tx + sx, ty + sy, z, out var b) &&
                    Onto(tx - sx, ty - sy, z, out var c) && Onto(x - sx, y - sy, z, out var d))
                {
                    Shape(new[] { a, b, c, d });
                    drew = true;
                }
            }

            var ring = new PointF[RingSides];
            var whole = true;
            for (var i = 0; i < RingSides && whole; i++)
            {
                var angle = i * MathF.Tau / RingSides;
                whole = Onto(tx + (attack.Radius * MathF.Cos(angle)), ty + (attack.Radius * MathF.Sin(angle)), z, out ring[i]);
            }

            if (!whole) { continue; }

            Shape(ring);
            var size = g.MeasureString(attack.Label, AttackFont);
            var label = new PointF(ring.Average(p => p.X) - (size.Width / 2), ring.Min(p => p.Y) - size.Height);
            g.DrawString(attack.Label, AttackFont, shadow, label.X + 1.5f, label.Y + 1.5f);
            g.DrawString(attack.Label, AttackFont, text, label);
            this.Touch(label.X, label.Y, size.Width + 3, size.Height + 3);
            drew = true;
        }

        return drew;
    }
}
