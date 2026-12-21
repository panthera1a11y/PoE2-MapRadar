using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>The shapes the player's own marker on the map can take.</summary>
internal enum PlayerShape { Reticle, Ring, Dot, Square, Diamond, Triangle, Star, Cross }

internal sealed partial class OverlayForm
{
    internal const int MinPlayerSize = 8;
    internal const int MaxPlayerSize = 64;

    internal static readonly Color DefaultPlayerColor = Color.FromArgb(255, 90, 60);

    internal PlayerShape PlayerShape = PlayerShape.Dot;
    internal Color PlayerColor = DefaultPlayerColor;

    /// <summary>Across the whole marker, in pixels.</summary>
    internal int PlayerSize = 8;

    /// <summary>The colour's alpha is the layer's opacity.</summary>
    private static void DrawPlayerMarker(Graphics g, PlayerShape shape, Color colour, PointF at, int size)
    {
        if (colour.A == 0) { return; }

        var r = size / 2f;
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using var pen = new Pen(colour, Math.Max(2f, size / 14f));
        using var fill = new SolidBrush(colour);
        using var rim = new Pen(Color.FromArgb(colour.A, 20, 20, 20), 1.5f);

        PointF P(float x, float y) => new(at.X + (x * r), at.Y + (y * r));
        void Solid(params PointF[] corners)
        {
            g.FillPolygon(fill, corners);
            g.DrawPolygon(rim, corners);
        }

        switch (shape)
        {
            case PlayerShape.Ring:
                g.DrawEllipse(pen, at.X - r, at.Y - r, size, size);
                break;
            case PlayerShape.Dot:
                g.FillEllipse(fill, at.X - r, at.Y - r, size, size);
                g.DrawEllipse(rim, at.X - r, at.Y - r, size, size);
                break;
            case PlayerShape.Square:
                Solid(P(-0.8f, -0.8f), P(0.8f, -0.8f), P(0.8f, 0.8f), P(-0.8f, 0.8f));
                break;
            case PlayerShape.Diamond:
                Solid(P(0, -1), P(1, 0), P(0, 1), P(-1, 0));
                break;
            case PlayerShape.Triangle:
                Solid(P(0, -1), P(0.87f, 0.6f), P(-0.87f, 0.6f));
                break;
            case PlayerShape.Star:
                Solid(Enumerable.Range(0, 10).Select(i =>
                {
                    var angle = (i * Math.PI / 5) - (Math.PI / 2);
                    var reach = i % 2 == 0 ? 1f : 0.45f;
                    return P(reach * (float)Math.Cos(angle), reach * (float)Math.Sin(angle));
                }).ToArray());
                break;
            case PlayerShape.Cross:
                g.DrawLine(pen, P(-1, 0), P(1, 0));
                g.DrawLine(pen, P(0, -1), P(0, 1));
                break;
            default: // Reticle: a ring with four ticks
                var ring = r * 0.57f;
                g.DrawEllipse(pen, at.X - ring, at.Y - ring, 2 * ring, 2 * ring);
                g.DrawLine(pen, P(-1, 0), P(-0.29f, 0));
                g.DrawLine(pen, P(0.29f, 0), P(1, 0));
                g.DrawLine(pen, P(0, -1), P(0, -0.29f));
                g.DrawLine(pen, P(0, 0.29f), P(0, 1));
                break;
        }

        g.SmoothingMode = smoothing;
    }
}
