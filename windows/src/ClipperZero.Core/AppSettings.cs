using System.Text.Json;

namespace ClipperZero.Core;

/// <summary>User preferences, kept as a small JSON file next to the database.</summary>
public sealed class AppSettings
{
    public const int MinHistoryLimit = 100;
    public const int MaxHistoryLimit = 10_000;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private string? _path;
    private int _historyLimit = 1000;

    public bool HasCompletedOnboarding { get; set; }
    public bool AutoDetectSensitive { get; set; } = true;
    public bool PlaySoundOnCopy { get; set; }
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>False for the classic window in the middle of the screen.</summary>
    public bool OpenPanelFromTopEdge { get; set; } = true;
    public bool ShelfEnabled { get; set; } = true;
    public int SecureItemTtlSeconds { get; set; } = 86_400;
    public string Hotkey { get; set; } = HotkeyGesture.Default.ToString();

    public int HistoryLimit
    {
        get => _historyLimit;
        set => _historyLimit = Math.Clamp(value, MinHistoryLimit, MaxHistoryLimit);
    }

    public static AppSettings Load(string path)
    {
        AppSettings? settings = null;
        try
        {
            if (File.Exists(path)) settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllBytes(path));
        }
        catch (JsonException)
        {
            // An unreadable file falls back to the defaults.
        }

        settings ??= new AppSettings();
        settings._path = path;
        return settings;
    }

    public void Save()
    {
        if (_path is null) return;
        var temporary = _path + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(this, Json));
        File.Move(temporary, _path, overwrite: true);
    }
}
