using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;

namespace Ripple;

/// <summary>The user's choices, saved shortly after each change. Use from the UI thread.</summary>
public sealed class Settings : INotifyPropertyChanged
{
    private static readonly string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ripple", "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private DispatcherTimer? _save;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>True until settings have been saved once.</summary>
    [JsonIgnore] public bool IsFirstRun { get; private set; }

    /// <summary>0 is the clearest glass, 1 the most opaque.</summary>
    public double GlassDensity { get; set => Set(ref field, Math.Clamp(value, 0, 1)); } = 0.5;
    /// <summary>0 turns the light around the pill off, 1 doubles it.</summary>
    public double LightLevel { get; set => Set(ref field, Math.Clamp(value, 0, 1)); } = 0.5;
    public bool Ripples { get; set => Set(ref field, value); } = true;
    public bool HideInFullscreen { get; set => Set(ref field, value); } = true;

    public bool Messages { get; set => Set(ref field, value); } = true;
    public bool Codes { get; set => Set(ref field, value); } = true;
    public double MessageSeconds { get; set => Set(ref field, Math.Clamp(value, 3, 10)); } = 5;

    public bool Music { get; set => Set(ref field, value); } = true;
    public bool MusicLight { get; set => Set(ref field, value); } = true;

    public bool Shelf { get; set => Set(ref field, value); } = true;

    public bool Devices { get; set => Set(ref field, value); } = true;
    public bool LowBattery { get; set => Set(ref field, value); } = true;
    public bool PrivacyLight { get; set => Set(ref field, value); } = true;

    public static Settings Load()
    {
        Settings? settings = null;
        bool exists = File.Exists(FilePath);
        try { if (exists) settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { } // start from the defaults
        settings ??= new Settings();
        settings.IsFirstRun = !exists;
        settings._save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        settings._save.Tick += (_, _) => settings.Save();
        return settings;
    }

    /// <summary>Removes everything Ripple stored, for uninstalling.</summary>
    public static void Delete()
    {
        try { Directory.Delete(Path.GetDirectoryName(FilePath)!, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // nothing there, or still in use
    }

    public void Save()
    {
        _save?.Stop();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Written aside first, so a crash midway cannot leave a broken file.
            string temporary = FilePath + ".new";
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, Json));
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // keep running with the choice unsaved
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        if (_save == null) return; // still loading
        _save.Stop();
        _save.Start();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
