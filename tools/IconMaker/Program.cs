// Draws the Ripple icon and writes it as a multi-size .ico plus a large .png.
// Usage: dotnet run --project tools/IconMaker -- <output folder>
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        string folder = args[0];
        Directory.CreateDirectory(folder);
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        var images = sizes.Select(size => size == 256 ? Png(Render(size)) : Dib(Render(size))).ToList();
        File.WriteAllBytes(Path.Combine(folder, "Ripple.png"), Png(Render(512)));

        using var writer = new BinaryWriter(File.Create(Path.Combine(folder, "Ripple.ico")));
        writer.Write((short)0); writer.Write((short)1); writer.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            writer.Write((byte)(sizes[i] % 256)); writer.Write((byte)(sizes[i] % 256)); // 0 means 256
            writer.Write((short)0); writer.Write((short)1); writer.Write((short)32);
            writer.Write(images[i].Length); writer.Write(offset);
            offset += images[i].Length;
        }
        images.ForEach(writer.Write);
    }

    /// <summary>
    /// A still lake at dusk seen from above, with the glass pill resting on it and ripples spreading from it.
    /// Small sizes keep fewer, stronger ripples so the shape stays readable.
    /// </summary>
    private static BitmapSource Render(int size)
    {
        const double full = 256;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / full, size / full));
            bool small = size <= 24, medium = size <= 48;
            var tile = new RectangleGeometry(new Rect(8, 8, 240, 240), 58, 58);
            var lake = new LinearGradientBrush(
                [new(Rgb(0x2B2F6B), 0), new(Rgb(0x1B1E48), 0.5), new(Rgb(0x0E1130), 1)], new Point(0.2, 0), new Point(0.8, 1));
            dc.DrawGeometry(lake, null, tile);
            dc.PushClip(tile);

            // The afterglow around the pill.
            var glow = new RadialGradientBrush([new(Argb(0x8C9C7EF5), 0), new(Argb(0x386A9CFA), 0.55), new(Argb(0x00000000), 1)])
                { Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5) };
            dc.DrawRectangle(glow, null, new Rect(-20, 10, 296, 236));

            // Ripples: each further out, thinner and fainter than the one before.
            (double Outset, double Width, double Opacity)[] ripples =
                small ? [(34, 15, 0.95)]
                : medium ? [(25, 9, 0.95), (51, 7, 0.5)]
                : [(20, 5.5, 0.95), (40, 4.2, 0.55), (60, 3, 0.28)];
            double pillWidth = small ? 128 : medium ? 104 : 96, pillHeight = small ? 56 : medium ? 44 : 40;
            foreach (var (outset, width, opacity) in ripples)
            {
                dc.PushOpacity(opacity);
                Pill(dc, null, new Pen(Flow(), width), pillWidth + outset * 2, pillHeight + outset * 2);
                dc.Pop();
            }

            // The pill itself: white glass, slightly denser at the bottom.
            Pill(dc, new LinearGradientBrush([new(Rgb(0xFFFFFF), 0), new(Rgb(0xDDE3FF), 1)], 90), null, pillWidth, pillHeight);
            dc.Pop();

            if (!small)
            {
                // A hairline of light along the tile's upper edge.
                var rim = new LinearGradientBrush([new(Argb(0x66FFFFFF), 0), new(Argb(0x0AFFFFFF), 0.5), new(Argb(0x1EFFFFFF), 1)], 90);
                dc.DrawRoundedRectangle(null, new Pen(rim, 2.5), new Rect(9.25, 9.25, 237.5, 237.5), 57, 57);
            }
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static void Pill(DrawingContext dc, Brush? fill, Pen? pen, double width, double height) =>
        dc.DrawRoundedRectangle(fill, pen, new Rect(128 - width / 2, 128 - height / 2, width, height), height / 2, height / 2);

    // The colours of the app's own halo.
    private static LinearGradientBrush Flow() => new(
        [new(Rgb(0x6A9CFA), 0), new(Rgb(0x9C7EF5), 0.28), new(Rgb(0xEE7CB8), 0.54), new(Rgb(0xFA9A82), 0.78), new(Rgb(0xF5C880), 1)],
        new Point(0, 0.25), new Point(1, 0.75));

    private static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    private static Color Argb(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    /// <summary>The classic icon format. Several programs cannot read PNG for sizes below 256.</summary>
    private static byte[] Dib(BitmapSource image)
    {
        int size = image.PixelWidth, maskBytes = (size + 31) / 32 * 4 * size;
        var pixels = new byte[size * size * 4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, size * 4, 0);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(40); writer.Write(size); writer.Write(size * 2); // colour plus mask height
        writer.Write((short)1); writer.Write((short)32);
        writer.Write(0); writer.Write(pixels.Length + maskBytes);
        writer.Write(new byte[16]);
        for (int row = size - 1; row >= 0; row--) writer.Write(pixels, row * size * 4, size * 4); // bottom up
        writer.Write(new byte[maskBytes]); // unused: the alpha channel decides
        return stream.ToArray();
    }

    private static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
