using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClipperZero.App.Services;
using ClipperZero.Core;
using Microsoft.Win32;

namespace ClipperZero.App.Views;

public partial class SettingsWindow : Window
{
    private const string ReleasesUrl = "https://github.com/TalhaSelimhan/clipper-zero/releases";

    private readonly AppSettings _settings = App.Current.Settings;
    private readonly ClipStore _store = App.Current.Store;
    private readonly UpdateService _updates = App.Current.Updates;

    /// <summary>True while controls are being filled, so that this does not count as the user changing something.</summary>
    private bool _isLoading = true;
    private bool _isRecordingHotkey;

    public SettingsWindow()
    {
        InitializeComponent();
        LoadGeneral();
        LoadExcludedApps();
        LoadSnippets();
        VersionText.Text = $"Version {_updates.CurrentVersion}";
        CheckForUpdates.IsChecked = _settings.CheckForUpdates;
        ShowUpdateStatus();
        _isLoading = false;

        _store.Changed += LoadSnippets;
        _updates.Changed += ShowUpdateStatus;
        Closed += (_, _) =>
        {
            _store.Changed -= LoadSnippets;
            _updates.Changed -= ShowUpdateStatus;
            StopRecordingHotkey();
        };
    }

    // ---- General ----

    private void LoadGeneral()
    {
        LaunchAtLogin.IsChecked = StartupRegistration.IsEnabled;
        HotkeyButton.Content = _settings.Hotkey;
        PanelStyle.SelectedIndex = _settings.OpenPanelFromTopEdge ? 0 : 1;
        UseShelf.IsChecked = _settings.ShelfEnabled;
        HistoryLimit.Maximum = AppSettings.MaxHistoryLimit;
        HistoryLimit.Minimum = AppSettings.MinHistoryLimit;
        HistoryLimit.Value = _settings.HistoryLimit;
        ShowHistoryLimit();
        AutoDetect.IsChecked = _settings.AutoDetectSensitive;
        Expiration.SelectedValue = _settings.SecureItemTtlSeconds.ToString(CultureInfo.InvariantCulture);
        PlaySound.IsChecked = _settings.PlaySoundOnCopy;
    }

    private void ShowHistoryLimit() => HistoryLimitText.Text = $"{_settings.HistoryLimit:N0} clips";

    private void OnLaunchAtLogin(object sender, RoutedEventArgs e) => StartupRegistration.IsEnabled = LaunchAtLogin.IsChecked == true;

    private void OnPanelStyle(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoading) App.Current.ChoosePanel(opensFromTopEdge: PanelStyle.SelectedIndex == 0);
    }

    private void OnUseShelf(object sender, RoutedEventArgs e) => App.Current.EnableShelf(UseShelf.IsChecked == true);

    private void OnHistoryLimit(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading) return;
        _settings.HistoryLimit = (int)HistoryLimit.Value;
        _settings.Save();
        ShowHistoryLimit();
    }

    private void OnAutoDetect(object sender, RoutedEventArgs e)
    {
        _settings.AutoDetectSensitive = AutoDetect.IsChecked == true;
        _settings.Save();
    }

    private void OnExpiration(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || Expiration.SelectedValue is not string seconds) return;
        _settings.SecureItemTtlSeconds = int.Parse(seconds, CultureInfo.InvariantCulture);
        _settings.Save();
    }

    private void OnPlaySound(object sender, RoutedEventArgs e)
    {
        _settings.PlaySoundOnCopy = PlaySound.IsChecked == true;
        _settings.Save();
    }

    // ---- Hotkey ----

    private void OnRecordHotkey(object sender, RoutedEventArgs e)
    {
        if (_isRecordingHotkey) return;
        _isRecordingHotkey = true;
        App.Current.SuspendHotkey(true);
        HotkeyButton.Content = "Press the new keys";
        HotkeyHint.Text = "Use Ctrl, Alt or Win with a letter, digit or F key. Esc cancels.";
        HotkeyButton.Focus();
    }

    private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        if (!_isRecordingHotkey) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            StopRecordingHotkey();
            return;
        }

        var parts = new List<string>();
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) parts.Add("Win");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(key is >= Key.D0 and <= Key.D9 ? key.ToString()[1..] : key.ToString());
        if (HotkeyGesture.Parse(string.Join('+', parts)) is not { } gesture) return; // for example only Ctrl so far

        var changed = App.Current.ChangeHotkey(gesture);
        StopRecordingHotkey();
        if (!changed) HotkeyHint.Text = $"{gesture} is already used by Windows or another app.";
    }

    private void OnHotkeyFocusLost(object sender, KeyboardFocusChangedEventArgs e) => StopRecordingHotkey();

    private void StopRecordingHotkey()
    {
        if (!_isRecordingHotkey) return;
        _isRecordingHotkey = false;
        App.Current.SuspendHotkey(false);
        HotkeyButton.Content = _settings.Hotkey;
        HotkeyHint.Text = "Opens the panel from any app";
    }

    // ---- Excluded apps ----

    private void LoadExcludedApps()
    {
        var apps = _store.GetExcludedApps();
        ExcludedApps.ItemsSource = apps;
        NoExcludedApps.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AddOnePassword.IsEnabled = !_store.IsExcluded((string)AddOnePassword.Tag);
        AddBitwarden.IsEnabled = !_store.IsExcluded((string)AddBitwarden.Tag);
    }

    private void OnAddApp(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose an app to exclude",
            Filter = "Apps (*.exe)|*.exe",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        };
        if (dialog.ShowDialog(this) != true) return;
        var app = SourceApps.FromPath(dialog.FileName);
        _store.AddExcludedApp(app.AppId, app.Name);
        LoadExcludedApps();
    }

    private void OnAddKnownApp(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        _store.AddExcludedApp((string)button.Tag, ((string)button.Content)["Add ".Length..]);
        LoadExcludedApps();
    }

    private void OnRemoveApp(object sender, RoutedEventArgs e)
    {
        _store.RemoveExcludedApp(((ExcludedApp)((FrameworkElement)sender).DataContext).AppId);
        LoadExcludedApps();
    }

    // ---- Snippets ----

    private sealed record SnippetEntry(Snippet Snippet)
    {
        public override string ToString() =>
            (Snippet.IsSecure ? "🔒 " : "") + (Snippet.Name.Length == 0 ? "Untitled Snippet" : Snippet.Name);
    }

    private Snippet? SelectedSnippet => (Snippets.SelectedItem as SnippetEntry)?.Snippet;

    private void LoadSnippets() => LoadSnippets(SelectedSnippet?.Id);

    private void LoadSnippets(Guid? selected)
    {
        var wasLoading = _isLoading;
        _isLoading = true;
        var entries = _store.GetSnippets().Select(snippet => new SnippetEntry(snippet)).ToList();
        Snippets.ItemsSource = entries;
        Snippets.SelectedItem = entries.Find(entry => entry.Snippet.Id == selected) ?? entries.FirstOrDefault();
        NoSnippets.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowSelectedSnippet();
        _isLoading = wasLoading;
    }

    private void ShowSelectedSnippet()
    {
        var snippet = SelectedSnippet;
        SnippetEditor.Visibility = snippet is null ? Visibility.Collapsed : Visibility.Visible;
        DeleteSnippet.IsEnabled = snippet is not null;
        MoveSnippetUp.IsEnabled = Snippets.SelectedIndex > 0;
        MoveSnippetDown.IsEnabled = snippet is not null && Snippets.SelectedIndex < Snippets.Items.Count - 1;
        if (snippet is null) return;

        // Writing the same text again would move the caret while the user types.
        var value = snippet.IsSecure ? "••••••••" : snippet.Value;
        if (SnippetName.Text != snippet.Name) SnippetName.Text = snippet.Name;
        if (SnippetValue.Text != value) SnippetValue.Text = value;
        SnippetValue.IsEnabled = !snippet.IsSecure;
        SecureSnippet.Content = snippet.IsSecure ? "Remove Secure" : "Mark as Secure";
    }

    private void OnSnippetSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;
        _isLoading = true;
        ShowSelectedSnippet();
        _isLoading = false;
    }

    private void OnSnippetNameChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isLoading && SelectedSnippet is { } snippet) _store.RenameSnippet(snippet.Id, SnippetName.Text);
    }

    private void OnSnippetValueChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isLoading && SelectedSnippet is { } snippet) _store.SetSnippetValue(snippet.Id, SnippetValue.Text);
    }

    private void OnAddSnippet(object sender, RoutedEventArgs e)
    {
        LoadSnippets(_store.AddSnippet("", ""));
        SnippetName.Focus();
    }

    private void OnDeleteSnippet(object sender, RoutedEventArgs e)
    {
        if (SelectedSnippet is { } snippet) _store.DeleteSnippet(snippet.Id);
    }

    private void OnMoveUp(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void OnMoveDown(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int offset)
    {
        if (SelectedSnippet is { } snippet) _store.MoveSnippet(snippet.Id, offset);
    }

    private async void OnToggleSecureSnippet(object sender, RoutedEventArgs e)
    {
        if (SelectedSnippet is not { } snippet) return;
        SecureSnippet.IsEnabled = false;
        await App.Current.SecureItems.ToggleSecureAsync(new PanelItem(snippet));
        SecureSnippet.IsEnabled = true;
    }

    // ---- About ----

    private void ShowUpdateStatus()
    {
        var isReady = _updates.Status == UpdateStatus.Ready;
        UpdateButton.Content = isReady ? "Restart to Update" : "Check for Updates";
        UpdateButton.IsEnabled = _updates.IsSupported && _updates.Status is not (UpdateStatus.Checking or UpdateStatus.Downloading);
        CheckForUpdates.IsEnabled = _updates.IsSupported;
        UpdateText.Text = !_updates.IsSupported
            ? "Updates work when the app is installed with the installer."
            : _updates.Status switch
            {
                UpdateStatus.Checking => "Checking…",
                UpdateStatus.Downloading => "Downloading a new version…",
                UpdateStatus.UpToDate => "This is the newest version.",
                UpdateStatus.Ready => $"Version {_updates.ReadyVersion} is ready to install.",
                UpdateStatus.Failed => "The update did not work. Check your connection and try again.",
                _ => "",
            };
    }

    private async void OnUpdate(object sender, RoutedEventArgs e)
    {
        if (_updates.Status == UpdateStatus.Ready) App.Current.RestartToUpdate();
        else await _updates.CheckAsync();
    }

    private void OnCheckForUpdates(object sender, RoutedEventArgs e)
    {
        _settings.CheckForUpdates = CheckForUpdates.IsChecked == true;
        _settings.Save();
    }

    private void OnOpenReleases(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(ReleasesUrl) { UseShellExecute = true })?.Dispose();
}
