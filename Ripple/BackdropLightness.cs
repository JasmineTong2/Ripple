namespace Ripple;

/// <summary>
/// Measures how light the screen is around the pill, so its ink can stay readable on clear glass.
/// The pixels are averaged in memory and discarded.
/// </summary>
internal static unsafe class BackdropLightness
{
    private const int Columns = 48, Rows = 16;

    /// <summary>Returns 0 (black) to 1 (white), or null if the screen cannot be read. All values are physical pixels.</summary>
    /// <param name="gap">Width of the ring around the pill to ignore, because its shadow falls there.</param>
    /// <param name="areaWidth">Size of the area to read, centred on the pill. Keep it fixed, so resizing the pill does not change the verdict.</param>
    public static double? Measure(int x, int y, int width, int height, int gap, int areaWidth, int areaHeight)
    {
        int left = x + (width - areaWidth) / 2, top = y;

        nint screen = Native.GetDC(0);
        if (screen == 0) return null;
        nint memory = Native.CreateCompatibleDC(screen);
        var info = new Native.BitmapInfo { Size = 40, Width = Columns, Height = -Rows, Planes = 1, BitCount = 32 };
        nint bitmap = Native.CreateDIBSection(memory, in info, 0, out byte* pixels, 0, 0);
        nint previous = 0;
        try
        {
            if (bitmap == 0) return null;
            previous = Native.SelectObject(memory, bitmap);
            Native.SetStretchBltMode(memory, 4); // HALFTONE averages the pixels it shrinks
            if (!Native.StretchBlt(memory, 0, 0, Columns, Rows, screen, left, top, areaWidth, areaHeight, 0x00CC0020)) return null;
            Native.GdiFlush();

            double sum = 0;
            int count = 0;
            for (int row = 0; row < Rows; row++)
            for (int column = 0; column < Columns; column++)
            {
                double px = left + (column + 0.5) * areaWidth / Columns, py = top + (row + 0.5) * areaHeight / Rows;
                if (px > x - gap && px < x + width + gap && py < y + height + gap) continue;
                byte* p = pixels + (row * Columns + column) * 4; // B, G, R, unused
                sum += (0.114 * p[0] + 0.587 * p[1] + 0.299 * p[2]) / 255;
                count++;
            }
            return count == 0 ? null : sum / count;
        }
        finally
        {
            if (previous != 0) Native.SelectObject(memory, previous);
            if (bitmap != 0) Native.DeleteObject(bitmap);
            Native.DeleteDC(memory);
            Native.ReleaseDC(0, screen);
        }
    }
}
