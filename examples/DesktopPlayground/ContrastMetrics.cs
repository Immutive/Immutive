using Media = System.Windows.Media;

internal static partial class Program
{
    private static Color Opaque(Media.Brush brush)
    {
        if (brush is not Media.SolidColorBrush { Opacity: 1, Color.A: 255 } solid)
            throw new InvalidOperationException($"Expected an opaque host brush, got {brush}");
        return Color.FromArgb(solid.Color.R, solid.Color.G, solid.Color.B);
    }

    private static void CheckPair(Color foreground, Color background, string part)
    {
        // WCAG relative luminance for opaque sRGB text and backgrounds.
        static double Linear(double channel) =>
            channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        static double Luminance(Color c) =>
            0.2126 * Linear(c.R / 255d) + 0.7152 * Linear(c.G / 255d) + 0.0722 * Linear(c.B / 255d);
        double a = Luminance(foreground), b = Luminance(background);
        double ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        Assert(foreground.A == 255 && background.A == 255 && ratio >= 4.5,
            $"{part} contrast {ratio:F2} for {foreground} on {background}");
    }
}
