using ClipperZero.Core;
using Microsoft.Data.Sqlite;

namespace ClipperZero.Core.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-zero-storage").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string DatabasePath => Path.Combine(_folder, "clips.db");
    private string SettingsPath => Path.Combine(_folder, "settings.json");

    [Fact]
    public void Data_is_still_there_after_a_restart()
    {
        using (var store = ClipStore.Open(DatabasePath)) store.AddSnippet("a", "b");
        using (var store = ClipStore.Open(DatabasePath)) Assert.Equal("b", Assert.Single(store.GetSnippets()).Value);
    }

    [Fact]
    public void A_corrupt_database_is_set_aside_and_replaced()
    {
        File.WriteAllText(DatabasePath, new string('x', 5000));
        using var store = ClipStore.Open(DatabasePath);
        Assert.Empty(store.GetClips());
        Assert.Single(Directory.GetFiles(_folder, "clips.db.unusable-*"));
    }

    [Fact]
    public void A_database_from_a_newer_version_is_set_aside_not_changed()
    {
        using (var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE future (x); PRAGMA user_version = 99;";
            command.ExecuteNonQuery();
        }

        using var store = ClipStore.Open(DatabasePath);
        Assert.Empty(store.GetClips());
        Assert.Single(Directory.GetFiles(_folder, "clips.db.unusable-*"));
    }

    [Fact]
    public void Settings_are_saved_and_kept_in_range()
    {
        var settings = AppSettings.Load(SettingsPath);
        Assert.Equal(1000, settings.HistoryLimit);
        settings.HistoryLimit = 5;
        settings.PlaySoundOnCopy = true;
        settings.CheckForUpdates = false;
        settings.Save();

        var loaded = AppSettings.Load(SettingsPath);
        Assert.Equal(100, loaded.HistoryLimit);
        Assert.True(loaded.PlaySoundOnCopy);
        Assert.False(loaded.CheckForUpdates);
    }

    [Fact]
    public void Broken_settings_fall_back_to_defaults()
    {
        File.WriteAllText(SettingsPath, "{ not json");
        Assert.True(AppSettings.Load(SettingsPath).AutoDetectSensitive);
    }

    [Theory]
    [InlineData("Ctrl+Shift+V", "Ctrl+Shift+V", 0x56)]
    [InlineData("alt + win + 7", "Win+Alt+7", 0x37)]
    [InlineData("F12", "F12", 0x7B)]
    [InlineData("V", null, 0)]
    [InlineData("Shift+V", null, 0)]
    [InlineData("Ctrl+", null, 0)]
    [InlineData("Ctrl+F25", null, 0)]
    [InlineData("Hyper+V", null, 0)]
    [InlineData("", null, 0)]
    public void Hotkeys_are_parsed(string text, string? expected, uint virtualKey)
    {
        var gesture = HotkeyGesture.Parse(text);
        Assert.Equal(expected, gesture?.ToString());
        if (gesture is not null) Assert.Equal(virtualKey, gesture.VirtualKey);
    }

    [Theory]
    [InlineData(0, "now")]
    [InlineData(34, "34s ago")]
    [InlineData(150, "2m ago")]
    [InlineData(7200, "2h ago")]
    [InlineData(86400 * 3, "3d ago")]
    [InlineData(86400 * 15, "2w ago")]
    [InlineData(86400 * 400, "1y ago")]
    public void Ages_are_short(int seconds, string expected)
    {
        var now = DateTimeOffset.UnixEpoch.AddYears(50);
        Assert.Equal(expected, RelativeTime.Describe(now.AddSeconds(-seconds), now));
    }

    [Theory]
    [InlineData("#FF8800")]
    [InlineData("#ff880080")]
    [InlineData("rgb(255, 136, 0)")]
    [InlineData("rgba(255,136,0,0.5)")]
    public void Colors_are_parsed(string text) => Assert.Equal(new ColorValue(255, 136, 0), ColorValue.Parse(text));
}
