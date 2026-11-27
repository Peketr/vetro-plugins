using System;

namespace SoundbarOverlay
{
    public enum Edge { Left, Right, Top, Bottom }

    /// <summary>
    /// Where every part of the bar goes, for one edge and one screen size (no EFL, so it is tested without a TV). The geometry of
    /// Vetro UI's Volume bar in its 2024+ look (dock/src/Core/VolumePlacement.cs on the soundbar-cec-volume branch): a slim capsule
    /// 96 px from the edge, the level number at its head, the icon at its foot, the name outside the capsule on the bar's axis.
    /// </summary>
    public sealed class Placement
    {
        public const int Margin = 96, Pad = 4;
        public const int Thickness = 64, LongVertical = 440, LongHorizontal = 560;
        public const int Inset = 4, IconSize = 32, NumberSize = 34, LabelSize = 24;
        public const int NumberBand = 64, LabelGap = 12, LabelBand = 36, LabelRoom = 256;
        public const int Inner = Thickness - 2 * Inset;

        public bool Vertical;
        public int WinX, WinY, WinW, WinH;
        public int BodyX, BodyY, BodyW, BodyH;
        public int TrackX, TrackY, TrackW, TrackH;
        public int IconX, IconY, LabelX, LabelY;
        public int NumberCenterX, NumberCenterY, NumberRight;

        public static Edge ParseEdge(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "right": return Edge.Right;
                case "top": return Edge.Top;
                case "bottom": return Edge.Bottom;
                default: return Edge.Left;
            }
        }

        public static Placement For(Edge edge, int screenW, int screenH)
        {
            var p = new Placement();
            p.Vertical = edge == Edge.Left || edge == Edge.Right;
            p.BodyW = p.Vertical ? Thickness : LongHorizontal;
            p.BodyH = p.Vertical ? LongVertical : Thickness;
            p.BodyX = edge == Edge.Left ? Margin : edge == Edge.Right ? screenW - Margin - p.BodyW : (screenW - p.BodyW) / 2;
            p.BodyY = edge == Edge.Top ? Margin : edge == Edge.Bottom ? screenH - Margin - p.BodyH : (screenH - p.BodyH) / 2;
            int half = Inner / 2;
            if (p.Vertical)
            {
                p.TrackX = p.BodyX + Inset; p.TrackW = Inner;
                p.TrackY = p.BodyY + Inset; p.TrackH = p.BodyH - 2 * Inset;
                p.IconX = p.TrackX + half - IconSize / 2; p.IconY = p.TrackY + p.TrackH - half - IconSize / 2;
                p.NumberCenterX = p.BodyX + p.BodyW / 2; p.NumberCenterY = p.BodyY + NumberBand / 2 + 2;
                p.LabelX = p.BodyX + p.BodyW / 2; p.LabelY = p.BodyY + p.BodyH + LabelGap;
                p.WinY = p.BodyY - Pad; p.WinH = p.BodyH + 2 * Pad + LabelGap + LabelBand;
                p.WinW = LabelRoom;
                p.WinX = Math.Max(0, Math.Min(screenW - p.WinW, p.LabelX - LabelRoom / 2));
            }
            else
            {
                p.TrackX = p.BodyX + Inset; p.TrackY = p.BodyY + Inset;
                p.TrackW = p.BodyW - 2 * Inset; p.TrackH = Inner;
                p.IconX = p.TrackX + half - IconSize / 2; p.IconY = p.TrackY + half - IconSize / 2;
                p.NumberRight = p.BodyX + p.BodyW - 20; p.NumberCenterY = p.BodyY + p.BodyH / 2;
                p.LabelX = p.BodyX + p.BodyW / 2;
                bool above = edge == Edge.Bottom;
                p.LabelY = above ? p.BodyY - LabelGap - LabelBand : p.BodyY + p.BodyH + LabelGap;
                p.WinX = p.BodyX - Pad; p.WinW = p.BodyW + 2 * Pad;
                p.WinH = p.BodyH + 2 * Pad + LabelGap + LabelBand;
                p.WinY = above ? p.LabelY : p.BodyY - Pad;
            }
            return p;
        }

        /// <summary>The level's length on a track of this length (0 when muted or silent, at least 1 px otherwise).</summary>
        public static int Fill(int volume, bool muted, int track)
        {
            if (muted || volume <= 0) return 0;
            return Math.Max(1, Math.Min(track, (int)Math.Round(track * (double)Math.Min(volume, 100) / 100)));
        }

        /// <summary>Opacity over time: a fade-in from when it was shown, full for the hold, a fade-out after <paramref name="until"/>.</summary>
        public const double HoldSeconds = 1.6, FadeInSeconds = 0.12, FadeOutSeconds = 0.22;
        public static double Alpha(double now, double shownAt, double until)
        {
            double a = Math.Min(1.0, (now - shownAt) / FadeInSeconds);
            if (now > until) a = Math.Min(a, 1.0 - (now - until) / FadeOutSeconds);
            return a;
        }
    }
}
