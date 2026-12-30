using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = Windows.UI.Color;

namespace Island;

/// <summary>Picks a few soft halo colours from an album cover.</summary>
internal static class CoverColors
{
    /// <summary>Returns five colours for a gradient, or null when the cover is practically grey.</summary>
    public static Color[]? Pick(ImageSource? cover)
    {
        if (cover is not BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } source) return null;
        const int size = 32, bins = 24;
        var small = new FormatConvertedBitmap(new TransformedBitmap(source,
            new ScaleTransform((double)size / source.PixelWidth, (double)size / source.PixelHeight)), PixelFormats.Bgr32, null, 0);
        int width = small.PixelWidth, height = small.PixelHeight;
        var pixels = new byte[width * height * 4];
        small.CopyPixels(pixels, width * 4, 0);

        var weight = new double[bins]; // how much vivid colour there is of each hue
        for (int i = 0; i < pixels.Length; i += 4)
        {
            var (hue, saturation, value) = ToHsv(pixels[i + 2], pixels[i + 1], pixels[i]);
            weight[(int)(hue / 360 * bins) % bins] += saturation * saturation * value;
        }
        if (weight.Sum() < width * height * 0.02) return null;

        var hues = new List<double>();
        double strongest = weight.Max();
        for (int n = 0; n < 3; n++)
        {
            int best = Array.IndexOf(weight, weight.Max());
            if (weight[best] < strongest * 0.12) break;
            hues.Add((best + 0.5) * 360 / bins);
            for (int near = -2; near <= 2; near++) weight[(best + near + bins) % bins] = 0;
        }
        // A cover in a single colour still needs some movement: add its neighbours on the colour wheel.
        if (hues.Count == 1) hues = [hues[0] - 28, hues[0], hues[0] + 28];
        hues.Sort();

        var colors = new Color[5];
        for (int i = 0; i < colors.Length; i++)
        {
            double at = (double)i / (colors.Length - 1) * (hues.Count - 1);
            int left = Math.Min((int)at, hues.Count - 2);
            colors[i] = Mix(Soft(hues[left]), Soft(hues[left + 1]), at - left);
        }
        return colors;
    }

    private static Color Soft(double hue)
    {
        const double saturation = 0.52, value = 0.98;
        double Channel(double n)
        {
            double k = (n + hue / 60 + 12) % 6;
            return value - value * saturation * Math.Clamp(Math.Min(k, 4 - k), 0, 1);
        }
        return Color.FromArgb(255, (byte)(Channel(5) * 255), (byte)(Channel(3) * 255), (byte)(Channel(1) * 255));
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static (double Hue, double Saturation, double Value) ToHsv(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), range = max - Math.Min(r, Math.Min(g, b));
        if (range == 0) return (0, 0, max / 255);
        double hue = max == r ? (g - b) / range : max == g ? 2 + (b - r) / range : 4 + (r - g) / range;
        return ((hue * 60 + 360) % 360, range / max, max / 255);
    }
}
