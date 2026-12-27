using System.Drawing;
using System.Text;
using System.Windows;
using System.Windows.Forms;
using ClipperZero.Core;
using Clipboard = System.Windows.Forms.Clipboard;
using DataFormats = System.Windows.Forms.DataFormats;
using DataObject = System.Windows.Forms.DataObject;

namespace ClipperZero.App.Tests;

public sealed partial class AppTests : IClassFixture<AppFixture>
{
    private const string AwsKey = "AKIAIOSFODNN7EXAMPLE";
    private readonly AppFixture _app;

    public AppTests(AppFixture app)
    {
        _app = app;
        _app.Reset();
    }

    private Clip Newest => _app.Store.GetClips()[0];

    [Fact]
    public void A_copy_in_another_app_is_recorded_with_its_source()
    {
        _app.Copy("hello from another app");
        Assert.Equal("hello from another app", Newest.PreviewText);
        Assert.False(string.IsNullOrEmpty(Newest.SourceAppName));
    }

    [Fact]
    public void Shortcut_opens_the_panel_and_escape_closes_it()
    {
        _app.OpenPanel();
        _app.Press(Keys.Escape);
        AppFixture.Eventually(() => !_app.IsPanelOpen, "Escape did not close the panel.");
        _app.OpenPanel();
        _app.Press(Keys.ControlKey, Keys.ShiftKey, Keys.V);
        AppFixture.Eventually(() => !_app.IsPanelOpen, "The shortcut did not close the panel.");
    }

    [Fact]
    public void Clicking_somewhere_else_closes_the_panel()
    {
        _app.OpenPanel();
        _app.FocusOther();
        AppFixture.Eventually(() => !_app.IsPanelOpen, "The panel stayed open.");
    }

    [Fact]
    public void Enter_pastes_the_selected_clip_into_the_previous_app()
    {
        _app.Copy("first");
        _app.Copy("second");
        _app.OpenPanel();
        _app.Press(Keys.Down);
        _app.Press(Keys.Enter);

        AppFixture.Eventually(() => _app.OtherText == "first", "The clip was not pasted.");
        Assert.False(_app.IsPanelOpen);
        Thread.Sleep(300);
        Assert.Equal(2, _app.Store.CountClips()); // the app's own paste is not a new copy
        Assert.Equal("first", Newest.PreviewText);
    }

    [Fact]
    public void Typing_searches_and_enter_pastes_the_match()
    {
        _app.Copy("apple pie");
        _app.Copy("banana bread");
        _app.OpenPanel();
        _app.Type("apple");
        AppFixture.Screenshot("panel-search");
        _app.Press(Keys.Enter);
        AppFixture.Eventually(() => _app.OtherText == "apple pie", "The match was not pasted.");
    }

    [Fact]
    public void Snippets_are_added_and_pasted_with_the_keyboard()
    {
        _app.OpenPanel();
        _app.Press(Keys.Right);
        _app.Press(Keys.ControlKey, Keys.N);
        Thread.Sleep(100);
        _app.Type("greet");
        _app.Press(Keys.Tab);
        _app.Type("hello");
        AppFixture.Screenshot("panel-new-snippet");
        _app.Press(Keys.Enter);
        AppFixture.Eventually(() => _app.Store.GetSnippets().Count == 1, "The snippet was not saved.");
        Assert.Equal(("greet", "hello"), (_app.Store.GetSnippets()[0].Name, _app.Store.GetSnippets()[0].Value));

        Thread.Sleep(100);
        _app.Press(Keys.Enter);
        AppFixture.Eventually(() => _app.OtherText == "hello", "The snippet was not pasted.");
    }

    [Fact]
    public void Images_survive_the_round_trip()
    {
        using var image = new Bitmap(300, 200);
        using (var graphics = Graphics.FromImage(image)) graphics.Clear(Color.FromArgb(10, 120, 230));
        image.SetPixel(0, 0, Color.FromArgb(255, 0, 0));
        var data = new DataObject();
        data.SetImage(image);
        _app.Copy(data);
        Assert.Equal(ClipContentType.Image, Newest.ContentType);
        Assert.NotNull(Newest.Thumbnail);

        _app.OnOther(Clipboard.Clear);
        CopyNewestFromPanel();
        _app.OnOther(() =>
        {
            using var copied = (Bitmap)Clipboard.GetImage()!;
            Assert.Equal(new System.Drawing.Size(300, 200), copied.Size);
            Assert.Equal(Color.FromArgb(255, 0, 0).ToArgb(), copied.GetPixel(0, 0).ToArgb());
            Assert.Equal(Color.FromArgb(10, 120, 230).ToArgb(), copied.GetPixel(299, 199).ToArgb());
        });
    }

    [Fact]
    public void Rich_text_and_files_survive_the_round_trip()
    {
        var rich = new DataObject();
        rich.SetData(DataFormats.Rtf, @"{\rtf1\ansi {\b bold}}");
        rich.SetData(DataFormats.UnicodeText, "bold");
        _app.Copy(rich);
        Assert.Equal(ClipContentType.RichText, Newest.ContentType);
        _app.OnOther(Clipboard.Clear);
        CopyNewestFromPanel();
        Assert.Contains(@"\b bold", _app.OnOther(() => Clipboard.TryGetData(DataFormats.Rtf, out string? rtf) ? rtf : null));
        Assert.Equal("bold", _app.OnOther(() => Clipboard.GetText()));
        _app.Press(Keys.Escape);

        var path = Environment.ProcessPath!;
        var files = new DataObject();
        files.SetFileDropList([path]);
        _app.Copy(files);
        Assert.Equal(ClipContentType.File, Newest.ContentType);
        _app.OnOther(Clipboard.Clear);
        CopyNewestFromPanel();
        Assert.Equal(path, _app.OnOther(() => Clipboard.GetFileDropList()[0]));
    }

    [Fact]
    public void Secrets_are_encrypted_on_disk()
    {
        _app.Copy(AwsKey);
        Assert.True(Newest.IsSecure);

        using var stream = new FileStream(_app.DatabasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        Assert.True(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(AwsKey)) < 0);
    }

    [Theory]
    [InlineData("ExcludeClipboardContentFromMonitorProcessing", 1)]
    [InlineData("CanIncludeInClipboardHistory", 0)]
    public void Copies_that_ask_to_stay_private_are_not_recorded(string format, int value)
    {
        var data = new DataObject(DataFormats.UnicodeText, "from a password manager");
        data.SetData(format, new MemoryStream(BitConverter.GetBytes(value)));
        _app.OnOther(() => Clipboard.SetDataObject(data, copy: true));
        Thread.Sleep(500);
        Assert.Equal(0, _app.Store.CountClips());
    }

    [Fact]
    public void Excluded_apps_are_not_recorded()
    {
        _app.Copy("before");
        var source = Path.GetFileName(Environment.ProcessPath!);
        _app.OnApp(() => _app.Store.AddExcludedApp(source, "This test"));
        _app.OnOther(() => Clipboard.SetText("after"));
        Thread.Sleep(500);
        Assert.Equal("before", Assert.Single(_app.Store.GetClips()).PreviewText);
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Every_window_opens(string theme)
    {
        _app.OnApp(() => _app.App.ThemeMode = theme == "dark" ? ThemeMode.Dark : ThemeMode.Light);
        FillWithExamples();

        _app.OpenPanel();
        AppFixture.Screenshot($"panel-clips-{theme}");
        for (var i = 0; i < 2; i++) _app.Press(Keys.Down);
        _app.Press(Keys.Tab);
        Thread.Sleep(300);
        AppFixture.Screenshot($"panel-preview-text-{theme}");
        for (var i = 0; i < 2; i++) _app.Press(Keys.Down);
        Thread.Sleep(800);
        AppFixture.Screenshot($"panel-preview-file-{theme}");
        _app.Press(Keys.Down);
        Thread.Sleep(300);
        AppFixture.Screenshot($"panel-preview-image-{theme}");
        _app.Press(Keys.Right);
        Thread.Sleep(200);
        AppFixture.Screenshot($"panel-snippets-{theme}");
        _app.Press(Keys.Escape);

        AppFixture.Eventually(() => !_app.OnApp(() => _app.Panel.IsVisible), "The panel did not go away.");

        var flyout = _app.OnApp(() => _app.App.Windows.OfType<Views.TrayFlyout>().Single());
        _app.OnApp(flyout.Toggle);
        Thread.Sleep(400);
        Assert.True(_app.OnApp(() => flyout.IsVisible));
        AppFixture.Screenshot($"tray-{theme}");
        _app.FocusOther();

        _app.OnApp(_app.App.OpenSettings);
        var settings = _app.OnApp(() => _app.App.Windows.OfType<Views.SettingsWindow>().Single());
        for (var tab = 0; tab < 4; tab++)
        {
            var index = tab;
            _app.OnApp(() => settings.Tabs.SelectedIndex = index);
            Thread.Sleep(400);
            AppFixture.Screenshot($"settings-{tab + 1}-{theme}");
        }
        _app.OnApp(settings.Close);
    }

    [Fact]
    public void Welcome_pages_open_and_closing_them_does_not_register_startup()
    {
        var before = _app.OnApp(() => Services.StartupRegistration.IsEnabled);
        var window = _app.OnApp(() =>
        {
            var onboarding = new Views.OnboardingWindow();
            onboarding.Show();
            onboarding.Activate();
            return onboarding;
        });
        for (var page = 1; page <= 5; page++)
        {
            Thread.Sleep(500);
            AppFixture.Screenshot($"welcome-{page}");
            if (page < 5) _app.Press(Keys.Enter);
        }
        _app.OnApp(window.Close);
        Assert.Equal(before, _app.OnApp(() => Services.StartupRegistration.IsEnabled));
    }

    [Fact]
    public void A_copy_that_was_not_installed_does_not_offer_updates()
    {
        _app.OnApp(_app.App.OpenSettings);
        var settings = _app.OnApp(() => _app.App.Windows.OfType<Views.SettingsWindow>().Single());
        Assert.False(_app.OnApp(() => settings.UpdateButton.IsEnabled));
        Assert.Contains("installer", _app.OnApp(() => settings.UpdateText.Text));
        _app.OnApp(settings.Close);
    }

    [Fact]
    public void The_classic_window_can_be_chosen_in_settings()
    {
        _app.OnApp(_app.App.OpenSettings);
        var settings = _app.OnApp(() => _app.App.Windows.OfType<Views.SettingsWindow>().Single());
        _app.OnApp(() => settings.PanelStyle.SelectedIndex = 1);
        _app.OnApp(settings.Close);
        _app.FocusOther();
        try
        {
            _app.Copy("from the classic window");
            _app.OpenPanel();
            Assert.False(_app.OnApp(() => _app.Panel.AllowsTransparency));
            AppFixture.Screenshot("panel-classic");
            _app.Press(Keys.Enter);
            AppFixture.Eventually(() => _app.OtherText == "from the classic window", "The clip was not pasted.");
        }
        finally
        {
            _app.OnApp(() => _app.App.ChoosePanel(opensFromTopEdge: true));
        }
        _app.OpenPanel();
        Assert.True(_app.OnApp(() => _app.Panel.AllowsTransparency));
    }

    private void CopyNewestFromPanel()
    {
        _app.OpenPanel();
        _app.Press(Keys.ControlKey, Keys.C);
        Thread.Sleep(200);
    }

    /// <summary>Oldest first, so the list ends up in the opposite order.</summary>
    private void FillWithExamples()
    {
        _app.Copy("You can save your last copied items");
        using (var image = new Bitmap(640, 360))
        {
            using (var graphics = Graphics.FromImage(image))
            using (var brush = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 640, 360), Color.MediumPurple, Color.DeepSkyBlue, 30f))
            {
                graphics.FillRectangle(brush, 0, 0, 640, 360);
            }
            var data = new DataObject();
            data.SetImage(image);
            _app.Copy(data);
        }
        var files = new DataObject();
        files.SetFileDropList([Environment.ProcessPath!]);
        _app.Copy(files);
        _app.Copy("https://github.com/TalhaSelimhan/clipper-zero");
        _app.Copy("You can preview long texts. Lorem ipsum dolor sit amet, consectetur adipiscing elit. "
            + "Sed do eiusmod tempor incididunt ut labore et dolore magna aliqua.\r\n\r\nUt enim ad minim veniam, quis nostrud exercitation.");
        _app.Copy("#FF8800");
        _app.Copy(AwsKey);
        _app.OnApp(() =>
        {
            _app.Store.SetPinned(_app.Store.GetClips()[3].Id, true);
            _app.Store.AddSnippet("Email signature", "Best regards,\nTalha");
            _app.Store.AddSnippet("Address", "Example Street 1, 34000 Istanbul");
        });
    }
}
