using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using ClipperZero.App.Interop;
using ClipperZero.App.Services;
using ClipperZero.Core;

namespace ClipperZero.App.Views;

public partial class PanelWindow : Window
{
    private readonly PanelViewModel _model;
    private nint _previousWindow;

    /// <summary>True while a prompt such as Windows Hello has the focus, so that the panel does not close behind it.</summary>
    private bool _isBusy;

    public PanelWindow(PanelViewModel model)
    {
        _model = model;
        DataContext = model;
        InitializeComponent();

        model.PropertyChanged += OnModelChanged;
        Deactivated += (_, _) =>
        {
            if (!_isBusy) HidePanel();
        };
        // The window is reused, so Alt+F4 only hides it.
        Closing += (_, closing) =>
        {
            closing.Cancel = true;
            HidePanel();
        };
        App.Current.Store.Changed += () =>
        {
            if (IsVisible) _model.Refresh();
        };
    }

    public void ShowPanel()
    {
        var active = NativeMethods.GetForegroundWindow();
        if (active != WindowPlacement.HandleOf(this)) _previousWindow = active;

        _model.Reset();
        UpdateHints();
        var monitor = WindowPlacement.MonitorOf(_previousWindow);
        WindowPlacement.PlaceNearCenter(this, monitor);
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
        Show();
        WindowPlacement.PlaceNearCenter(this, monitor); // again, because the size changes with the DPI of the new screen
        Tint.Opacity = WindowPlacement.ApplyFlyoutLook(this) ? 0.6 : 1;
        Activate();
        NativeMethods.SetForegroundWindow(WindowPlacement.HandleOf(this));
        SearchBox.Focus();
    }

    public void HidePanel()
    {
        if (!IsVisible) return;
        Hide();
        List.ItemsSource = null; // lets go of the images
    }

    // ---- State to view ----

    private void OnModelChanged(object? sender, PropertyChangedEventArgs change)
    {
        switch (change.PropertyName)
        {
            case nameof(PanelViewModel.Items):
                List.ItemsSource = _model.Items.Select(item => new RowView(item)).ToList();
                EmptyHint.Text = _model.Items.Count > 0 || _model.IsAddingSnippet ? ""
                    : _model.IsSearching ? "No results"
                    : _model.Segment == PanelSegment.Clips ? "Copy something and it will show up here" : "Press Ctrl+N to add a snippet";
                break;

            case nameof(PanelViewModel.SelectedIndex):
                List.SelectedIndex = _model.Items.Count == 0 ? -1 : _model.SelectedIndex;
                if (List.SelectedItem is { } selected) List.ScrollIntoView(selected);
                break;

            case nameof(PanelViewModel.SearchText):
                SearchHint.Visibility = _model.SearchText.Length == 0 ? Visibility.Visible : Visibility.Hidden;
                break;

            case nameof(PanelViewModel.Segment):
            case nameof(PanelViewModel.CanAddSnippet):
                ClipsSegment.IsChecked = _model.Segment == PanelSegment.Clips;
                SnippetsSegment.IsChecked = _model.Segment == PanelSegment.Snippets;
                UpdateHints();
                break;

            case nameof(PanelViewModel.IsAddingSnippet):
                if (_model.IsAddingSnippet) EmptyHint.Text = "";
                Dispatcher.BeginInvoke(() => (_model.IsAddingSnippet ? NameBox : SearchBox).Focus());
                break;

            case nameof(PanelViewModel.NewSnippetName):
                NameHint.Visibility = _model.NewSnippetName.Length == 0 ? Visibility.Visible : Visibility.Hidden;
                break;

            case nameof(PanelViewModel.NewSnippetValue):
                ValueHint.Visibility = _model.NewSnippetValue.Length == 0 ? Visibility.Visible : Visibility.Hidden;
                break;
        }
    }

    private void UpdateHints()
    {
        Hints.Children.Clear();
        AddHint("↑↓", "Navigate");
        AddHint("←→", "Switch");
        AddHint("Enter", "Paste");
        if (_model.CanAddSnippet) AddHint("Ctrl+N", "New");
        else AddHint("Ctrl+F", "Pin");
        AddHint("Tab", "Preview");
        AddHint("Ctrl+C", "Copy");
    }

    private void AddHint(string key, string label)
    {
        Hints.Children.Add(new Border { Style = (Style)FindResource("KeyCap"), Child = new TextBlock { Text = key } });
        Hints.Children.Add(new TextBlock { Style = (Style)FindResource("Caption"), Text = label, Margin = new Thickness(0, 0, 12, 0) });
    }

    // ---- Keyboard ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (_isBusy) return;
        e.Handled = _model.IsAddingSnippet ? HandleFormKey(e.Key) : HandleKey(e.Key, Keyboard.Modifiers);
    }

    private bool HandleFormKey(Key key)
    {
        switch (key)
        {
            case Key.Escape:
                _model.CancelAddSnippet();
                return true;
            case Key.Enter:
                // Go to the field that is still missing.
                if (!_model.SaveNewSnippet()) (_model.NewSnippetName.Trim().Length == 0 ? NameBox : ValueBox).Focus();
                return true;
            default:
                return false;
        }
    }

    private bool HandleKey(Key key, ModifierKeys modifiers)
    {
        var isSearching = _model.IsSearching;
        switch (key, modifiers)
        {
            case (Key.Escape, _): HidePanel(); return true;
            case (Key.Up, _): _model.MoveSelection(-1); return true;
            case (Key.Down, _): _model.MoveSelection(1); return true;
            case (Key.PageUp, _): _model.MoveSelection(-8); return true;
            case (Key.PageDown, _): _model.MoveSelection(8); return true;
            case (Key.Left, ModifierKeys.None) when !isSearching: _model.Segment = PanelSegment.Clips; return true;
            case (Key.Right, ModifierKeys.None) when !isSearching: _model.Segment = PanelSegment.Snippets; return true;
            case (Key.Enter, _): _ = UseSelectedAsync(paste: true); return true;
            case (Key.Tab, _): TogglePreview(); return true;
            case (Key.F, ModifierKeys.Control): _model.TogglePin(); return true;
            case (Key.C, ModifierKeys.Control) when SearchBox.SelectionLength == 0: _ = UseSelectedAsync(paste: false); return true;
            case (Key.N, ModifierKeys.Control): _model.BeginAddSnippet(); return true;
            case (Key.L, ModifierKeys.Control): _ = ToggleSecureAsync(); return true;
            case (Key.Delete, ModifierKeys.Control): _model.DeleteSelected(); return true;
            default: return false;
        }
    }

    // ---- Actions ----

    private void TogglePreview()
    {
        _model.IsExpanded = !_model.IsExpanded;
        if (List.SelectedItem is not { } selected) return;
        List.UpdateLayout();
        List.ScrollIntoView(selected);
    }

    private async Task UseSelectedAsync(bool paste)
    {
        if (_model.SelectedItem is not { } item) return;
        var target = _previousWindow;
        var copied = false;
        await WhileBusyAsync(async () => copied = await App.Current.Paste.CopyAsync(item));
        if (!copied) return;

        if (paste) HidePanel();
        _model.MarkUsed(item);
        if (paste) await PasteService.PasteIntoAsync(target);
    }

    private Task ToggleSecureAsync() => WhileBusyAsync(_model.ToggleSecureAsync);

    private async Task WhileBusyAsync(Func<Task> action)
    {
        if (_isBusy) return;
        _isBusy = true;
        try
        {
            await action();
        }
        finally
        {
            _isBusy = false;
            if (IsVisible && !IsActive) Activate();
        }
    }

    // ---- Mouse ----

    private void OnListMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is not ListBoxItem container) return;
        _model.SelectedIndex = List.ItemContainerGenerator.IndexFromContainer(container);
        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
        {
            e.Handled = true;
            _ = UseSelectedAsync(paste: true);
        }
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange > 0 && e.VerticalOffset + e.ViewportHeight > e.ExtentHeight - 100) _model.LoadMore();
    }

    private void OnSegmentClick(object sender, RoutedEventArgs e) =>
        _model.Segment = sender == ClipsSegment ? PanelSegment.Clips : PanelSegment.Snippets;

    private void OnClearSearch(object sender, RoutedEventArgs e) => _model.SearchText = "";

    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_model.SelectedItem is not { } item)
        {
            e.Handled = true;
            return;
        }
        PinMenuItem.Visibility = item.Clip is null ? Visibility.Collapsed : Visibility.Visible;
        PinMenuItem.Header = item.Clip?.IsPinned == true ? "Unpin" : "Pin";
        SecureMenuItem.Header = item.IsSecure ? "Mark as not secure" : "Mark as secure";
    }

    private void OnMenuPaste(object sender, RoutedEventArgs e) => _ = UseSelectedAsync(paste: true);
    private void OnMenuCopy(object sender, RoutedEventArgs e) => _ = UseSelectedAsync(paste: false);
    private void OnMenuPin(object sender, RoutedEventArgs e) => _model.TogglePin();
    private void OnMenuSecure(object sender, RoutedEventArgs e) => _ = ToggleSecureAsync();
    private void OnMenuDelete(object sender, RoutedEventArgs e) => _model.DeleteSelected();
}
