using Windows.UI;

namespace Island;

/// <summary>How the light around the pill looks.</summary>
/// <param name="Colors">Five gradient colours.</param>
/// <param name="Strength">0 to 1 for the light outside the pill. Keep it low: a tint at the edge, not a lamp.</param>
/// <param name="EdgeStrength">0 to 1 for the line on the rim.</param>
/// <param name="TurnSeconds">Time for the colours to travel once around.</param>
/// <param name="Ripple">Whether it starts with ripples, like a pebble dropped into a lake.</param>
internal sealed record HaloLook(Color[] Colors, float Strength, float EdgeStrength, double TurnSeconds, bool Ripple = false)
{
    // Softer versions of the colours that flow around Siri.
    public static readonly Color[] Default = [Rgb(0x6A9CFA), Rgb(0x9C7EF5), Rgb(0xEE7CB8), Rgb(0xFA9A82), Rgb(0xF5C880)];
    private static readonly Color[] Amber = [Rgb(0xFFD27A), Rgb(0xFFB45E), Rgb(0xFF9466), Rgb(0xFF7F6E), Rgb(0xFFB45E)];

    public static readonly HaloLook Message = new(Default, 0.36f, 0.5f, 11, Ripple: true);
    public static readonly HaloLook Device = new(Default, 0.26f, 0.4f, 11);
    public static readonly HaloLook LowBattery = new(Amber, 0.36f, 0.5f, 11);

    /// <summary>Faintest of all, because it stays for whole songs, but moving a little faster.</summary>
    public static HaloLook Music(Color[]? colors) => new(colors ?? Default, 0.24f, 0.4f, 7);

    private static Color Rgb(int rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
