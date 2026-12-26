using System.Windows;
using System.Windows.Input;
using ClipperZero.App.Interop;
using ClipperZero.Core;

namespace ClipperZero.App.Views;

/// <summary>The list that opens from the tray icon, the counterpart of the macOS menu bar window.</summary>
public partial class TrayFlyout : Window
{
    private const int RecentCount = 10;
    private DateTime _hiddenAt;

    public TrayFlyout()
    {
        InitializeComponent();
        Deactivated += (_, _) => HideFlyout();
        Closing += (_, closing) =>
        {
            closing.Cancel = true;
            HideFlyout();
        };
        PreviewKeyDown += (_, key) =>
        {
            if (key.Key == Key.Escape) HideFlyout();
        };
    }

    public void Toggle()
    {
        // The click on the tray icon has already closed the flyout by taking the focus away.
        if (IsVisible || DateTime.UtcNow - _hiddenAt < TimeSpan.FromMilliseconds(250)) return;

        LoadClips();
        OpenPanelButton.Content = $"{App.Current.Settings.Hotkey}  Open Panel";
        var monitor = WindowPlacement.MonitorUnderCursor();
        Show();
        UpdateLayout();
        WindowPlacement.PlaceNearTray(this, monitor);
        Tint.Opacity = WindowPlacement.ApplyFlyoutLook(this) ? 0.6 : 1;
        Activate();
        NativeMethods.SetForegroundWindow(WindowPlacement.HandleOf(this));
    }

    private void HideFlyout()
    {
        if (!IsVisible) return;
        Hide();
        _hiddenAt = DateTime.UtcNow;
    }

    private void LoadClips()
    {
        Recent.ItemsSource = Rows(App.Current.Store.GetClips(limit: RecentCount));
        Pinned.ItemsSource = Rows(App.Current.Store.GetPinnedClips());
        EmptyHint.Visibility = Recent.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PinnedTitle.Visibility = Pinned.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static List<RowView> Rows(IEnumerable<Clip> clips) => [.. clips.Select(clip => new RowView(new PanelItem(clip)))];

    private async void OnRowClick(object sender, RoutedEventArgs e)
    {
        var item = ((RowView)((FrameworkElement)sender).DataContext).Item;
        HideFlyout();
        if (item.IsSecure) App.Current.TogglePanel();
        else if (await App.Current.Paste.CopyAsync(item)) App.Current.Store.TouchClip(item.Id);
    }

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        App.Current.OpenSettings();
    }

    private void OnOpenPanel(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        App.Current.TogglePanel();
    }

    private void OnClearHistory(object sender, RoutedEventArgs e)
    {
        App.Current.Store.ClearHistory();
        LoadClips();
    }

    private void OnQuit(object sender, RoutedEventArgs e) => App.Current.Shutdown();
}
