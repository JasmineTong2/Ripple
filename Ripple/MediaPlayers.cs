using System.IO;
using System.Windows.Media;

namespace Ripple;

/// <summary>A running app that plays media, as offered in the player switcher.</summary>
/// <param name="ShowName">False when there are too many players to fit their names.</param>
public sealed record MediaPlayerChoice(string Id, string Name, ImageSource? Icon, bool IsSelected, bool ShowName);

/// <summary>Names and icons for the ids under which players register with Windows.</summary>
internal static class MediaPlayers
{
    private static readonly Dictionary<string, (string Name, ImageSource? Icon)> Known = [];

    public static (string Name, ImageSource? Icon) Describe(string id)
    {
        if (Known.TryGetValue(id, out var known)) return known;
        string target = @"shell:AppsFolder\" + id;
        string? name = ShellApp.GetName(target);
        // Some classic programs register as just "player.exe".
        if (name == null && id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            target = ProcessInfo.PathOf(Path.GetFileNameWithoutExtension(id)) ?? id;
            name = ProcessInfo.Description(target);
        }
        return Known[id] = (name ?? Path.GetFileNameWithoutExtension(id), ShellApp.GetIcon(target, 48));
    }
}
