using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>When to warn about life or mana: below a percentage of the maximum, or below a fixed number.</summary>
internal sealed class VitalAlert
{
    internal bool On;
    internal bool Percent = true;
    internal int Value = 35;

    internal bool Low(int current, int total) =>
        this.On && total > 0 && current > 0 && // 0: dead
        current < (this.Percent ? total * Math.Min(this.Value, 100) / 100.0 : this.Value);
}

/// <summary>
///     Low life and mana warnings: a coloured glow at the screen edges and a sound. Nothing is sent to the game.
///     Both values come from the player's Life component.
/// </summary>
internal sealed partial class OverlayForm
{
    private const ulong ManaTotal = 0x234; // then current, like LifeTotal (read 21.12.2026)

    internal VitalAlert LifeAlert = new();
    internal VitalAlert ManaAlert = new();
    internal bool AlertSound = true;

    /// <summary>Last values read, for the settings page; totals are 0 while unknown.</summary>
    internal (int Life, int LifeMax, int Mana, int ManaMax) Vitals;

    private ulong vitalsEntity;
    private ulong vitalsLife;
    private OverlayLayer? alertLayer;
    private (bool Life, bool Mana, Size Client) alertShown;

    private void UpdateVitals()
    {
        this.Vitals = this.ReadVitals();

        var client = this.ClientSize;
        var watching = !GameLog.Loading && this.gameWindow != IntPtr.Zero && GetForegroundWindow() == this.gameWindow &&
                       client.Width > 0 && client.Height > 0;
        var life = watching && this.LifeAlert.Low(this.Vitals.Life, this.Vitals.LifeMax);
        var mana = watching && this.ManaAlert.Low(this.Vitals.Mana, this.Vitals.ManaMax);

        if (!life && !mana)
        {
            this.alertLayer?.Clear();
            this.alertShown = default;
            return;
        }

        var wanted = (life, mana, client);
        if (this.alertShown != wanted)
        {
            // once as each one drops, not for as long as it stays low
            if (this.AlertSound && ((life && !this.alertShown.Life) || (mana && !this.alertShown.Mana)))
            {
                System.Media.SystemSounds.Hand.Play();
            }

            this.alertShown = wanted;
            this.alertLayer ??= new OverlayLayer();
            using (var g = this.alertLayer.Begin(client))
            {
                var band = client.Height / 14;
                if (life)
                {
                    var red = Color.FromArgb(230, 30, 20);
                    this.Glow(g, new Rectangle(0, 0, client.Width, band), red, 90);
                    this.Glow(g, new Rectangle(0, client.Height - band, client.Width, band), red, 270);
                    this.Glow(g, new Rectangle(0, 0, band, client.Height), red, 0);
                    this.Glow(g, new Rectangle(client.Width - band, 0, band, client.Height), red, 180);
                }

                if (mana) { this.Glow(g, new Rectangle(0, client.Height - band, client.Width, band), Color.FromArgb(40, 110, 255), 270); }

                g.Flush(FlushIntention.Sync);
            }

            this.KeepOnTop(this.alertLayer, this.alertLayer.End(this.PointToScreen(Point.Empty)));
        }
        else if (this.alertLayer is { } shown)
        {
            this.KeepOnTop(shown, false);
        }
    }

    /// <summary>Strongest on the side the gradient starts from, gone at the other.</summary>
    private void Glow(Graphics g, Rectangle area, Color colour, float angle)
    {
        using var brush = new LinearGradientBrush(area, Color.FromArgb(190, colour), Color.FromArgb(0, colour), angle);
        brush.WrapMode = WrapMode.TileFlipXY; // no seam on the first row
        g.FillRectangle(brush, area);
        this.alertLayer!.Touch(area);
    }

    private (int, int, int, int) ReadVitals()
    {
        if (this.handle == IntPtr.Zero || LocalPlayer.Current is not { } player) { return default; }

        if (player.Entity != this.vitalsEntity || this.vitalsLife == 0)
        {
            this.vitalsEntity = player.Entity;
            this.vitalsLife = EntityReader.ReadInfo(this.handle, player.Entity) is { } info &&
                              info.Components.TryGetValue("Life", out var component)
                ? component
                : 0;
        }

        var bytes = new byte[8];
        if (this.vitalsLife == 0 || !EntityReader.Read(this.handle, this.vitalsLife + EntityReader.LifeTotal, bytes)) { return default; }

        var lifeMax = BitConverter.ToInt32(bytes, 0);
        var life = BitConverter.ToInt32(bytes, 4);
        if (!EntityReader.Read(this.handle, this.vitalsLife + ManaTotal, bytes)) { return default; }

        var manaMax = BitConverter.ToInt32(bytes, 0);
        var mana = BitConverter.ToInt32(bytes, 4);
        return lifeMax is > 0 and < 1_000_000 && manaMax is >= 0 and < 1_000_000 ? (life, lifeMax, mana, manaMax) : default;
    }
}
