namespace SoundbarOverlay
{
    /// <summary>The bar on screen, in either style: <see cref="Bar"/> (Modern, the default) or <see cref="ClassicBar"/>.</summary>
    internal interface IBar
    {
        void Show(int volume, bool muted);
    }

    internal enum Style { Modern, Classic }

    internal static class Bars
    {
        public static Style ParseStyle(string text)
        {
            return (text ?? "").Trim().ToLowerInvariant() == "classic" ? Style.Classic : Style.Modern;
        }

        public static IBar Create(Style style, string assets, string label, System.Action<string> log, Edge edge, int screenW, int screenH)
        {
            if (style == Style.Classic) return new ClassicBar(assets, log, edge, screenW, screenH);
            return new Bar(assets, label, log, edge, screenW, screenH);
        }
    }
}
