using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ClipperZero.App.Services;

namespace ClipperZero.App.Views;

public partial class OnboardingWindow : Window
{
    private sealed record Page(string Picture, Color Accent, string Icon, string Title, string Subtitle);

    private static readonly Page[] Pages =
    [
        new("welcome", Color.FromRgb(87, 143, 255), "\uE77F", "Welcome to Clipper Zero",
            "Everything you copy, saved and searchable. Always one shortcut away."),
        new("search", Color.FromRgb(64, 199, 224), "\uE721", "Instant Search",
            "Press the global shortcut anywhere to find any clip by content."),
        new("pins", Color.FromRgb(255, 158, 64), "\uE840", "Pin & Save Snippets",
            "Pin important clips forever. Save frequently used text as snippets."),
        new("privacy", Color.FromRgb(77, 217, 140), "\uEA18", "Your Privacy, Your Control",
            "Exclude sensitive apps. No taskbar button. No clutter."),
        new("ready", Color.FromRgb(166, 115, 255), "\uE930", "You're All Set",
            "Clipper Zero is in your system tray. Start copying."),
    ];

    private const int ShortcutPage = 1;
    private int _index;

    public OnboardingWindow()
    {
        InitializeComponent();
        foreach (var part in App.Current.Settings.Hotkey.Split('+'))
        {
            Keys.Children.Add(new Border { Style = (Style)FindResource("KeyCap"), Child = new TextBlock { Text = part } });
        }
        ShowPage(0);
    }

    private void ShowPage(int index)
    {
        _index = index;
        var page = Pages[index];
        var accent = new SolidColorBrush(page.Accent);

        Picture.Source = new BitmapImage(new Uri($"pack://application:,,,/ClipperZero;component/Assets/onboarding-{page.Picture}.jpg"));
        IconText.Text = page.Icon;
        IconText.Foreground = accent;
        IconFrame.Background = new SolidColorBrush(page.Accent) { Opacity = 0.15 };
        TitleText.Text = page.Title;
        SubtitleText.Text = page.Subtitle;
        Keys.Visibility = index == ShortcutPage ? Visibility.Visible : Visibility.Collapsed;
        LaunchAtLogin.Visibility = IsLastPage ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = index == 0 ? Visibility.Hidden : Visibility.Visible;
        NextButton.Content = IsLastPage ? "Get Started" : "Next";
        NextButton.Background = new SolidColorBrush(Color.Multiply(page.Accent, 0.65f)) { Opacity = 1 };

        Dots.Children.Clear();
        for (var i = 0; i < Pages.Length; i++)
        {
            Dots.Children.Add(new Ellipse
            {
                Width = 6, Height = 6, Margin = new Thickness(3, 0, 3, 0),
                Fill = i == index ? accent : new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            });
        }

        if (!SystemParameters.ClientAreaAnimation) return;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250));
        Picture.BeginAnimation(OpacityProperty, fade);
        PageContent.BeginAnimation(OpacityProperty, fade);
    }

    private bool IsLastPage => _index == Pages.Length - 1;

    private void OnNext(object sender, RoutedEventArgs e)
    {
        if (!IsLastPage)
        {
            ShowPage(_index + 1);
            return;
        }
        // Only on this button: closing the window early must not turn anything on.
        if (LaunchAtLogin.IsChecked == true) StartupRegistration.IsEnabled = true;
        Close();
    }

    private void OnBack(object sender, RoutedEventArgs e) => ShowPage(_index - 1);

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnDrag(object sender, MouseButtonEventArgs e) => DragMove();
}
