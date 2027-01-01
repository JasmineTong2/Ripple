namespace Ripple;

internal enum NoticeKind { Message, Device, LowBattery, Shelf }

/// <summary>Something to show on the island for a few seconds.</summary>
/// <param name="Target">Shell name of the app to open on click: an exe path or shell:AppsFolder\id.</param>
internal sealed record Notice(string App, string Title, string Body, string? Target)
{
    public NoticeKind Kind { get; init; }

    /// <summary>Icon-font character to show instead of the app's icon.</summary>
    public string? Glyph { get; init; }

    /// <summary>One-time code found in the message; a click copies it instead of opening the app.</summary>
    public string? Code { get; init; }
}
