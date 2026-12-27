using System.Text;
using ClipperZero.Core;

namespace ClipperZero.Core.Tests;

public sealed class CaptureTests : IDisposable
{
    private const string AwsKey = "AKIAIOSFODNN7EXAMPLE";
    private readonly TestWorld _world = new();

    public void Dispose() => _world.Dispose();

    private Clip Newest => _world.Store.GetClips()[0];

    [Fact]
    public void Copied_text_is_stored_with_its_source()
    {
        Assert.Equal(CaptureResult.Added, _world.Copy("hello", new SourceApp("notepad.exe", "Notepad")));

        Assert.Equal("hello", Newest.PreviewText);
        Assert.Equal(ClipContentType.Text, Newest.ContentType);
        Assert.Equal("Notepad", Newest.SourceAppName);
        Assert.Equal("hello", _world.Store.GetClipContent(Newest.Id)!.PlainText);
    }

    [Fact]
    public void Copying_the_same_text_again_moves_it_to_the_top()
    {
        _world.Copy("first");
        _world.Copy("second");
        Assert.Equal(CaptureResult.MovedToTop, _world.Copy("first"));

        Assert.Equal(["first", "second"], _world.Store.GetClips().Select(clip => clip.PreviewText));
    }

    [Fact]
    public void One_copy_that_is_announced_twice_is_stored_once()
    {
        var image = new RawClipboard { Png = [1, 2, 3] };
        Assert.Equal(CaptureResult.Added, _world.Copy(image));
        _world.Clock.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(CaptureResult.Ignored, _world.Capture.Capture(image, null));

        Assert.Equal(1, _world.Store.CountClips());
    }

    [Theory]
    [InlineData("https://example.com/a?b=c", ClipContentType.Link)]
    [InlineData("  https://example.com \r\n", ClipContentType.Link)]
    [InlineData("https://example.com is nice", ClipContentType.Text)]
    [InlineData("#FF8800", ClipContentType.Color)]
    [InlineData("rgb(255, 136, 0)", ClipContentType.Color)]
    [InlineData("#123", ClipContentType.Text)]
    [InlineData("just text", ClipContentType.Text)]
    public void Text_is_classified(string text, ClipContentType expected)
    {
        _world.Copy(text);
        Assert.Equal(expected, Newest.ContentType);
    }

    [Fact]
    public void Rich_text_keeps_both_the_formatting_and_the_plain_text()
    {
        _world.Copy(new RawClipboard { Text = "bold", Rtf = Encoding.ASCII.GetBytes(@"{\rtf1\b bold}") });

        var content = _world.Store.GetClipContent(Newest.Id)!;
        Assert.Equal(ClipContentType.RichText, content.ContentType);
        Assert.Equal("bold", content.PlainText);
        Assert.Equal(@"{\rtf1\b bold}", Encoding.ASCII.GetString(content.Content));
    }

    [Fact]
    public void Spreadsheet_cells_that_come_with_a_picture_stay_text()
    {
        _world.Copy(new RawClipboard { Text = "A1\tB1", Png = [1, 2, 3] });
        Assert.Equal(ClipContentType.Text, Newest.ContentType);
    }

    [Fact]
    public void Images_get_a_thumbnail()
    {
        _world.Copy(new RawClipboard { Png = [1, 2, 3] });
        Assert.Equal(ClipContentType.Image, Newest.ContentType);
        Assert.NotNull(Newest.Thumbnail);
    }

    [Fact]
    public void Files_are_named_and_keep_their_paths()
    {
        _world.Copy(new RawClipboard { Files = [@"C:\Users\me\report.pdf"] });
        Assert.Equal("report.pdf", Newest.PreviewText);
        Assert.Equal([@"C:\Users\me\report.pdf"], FileList.Decode(_world.Store.GetClipContent(Newest.Id)!.Content));

        _world.Copy(new RawClipboard { Files = [@"C:\a.txt", @"C:\b.txt"] });
        Assert.Equal("2 files", Newest.PreviewText);
    }

    [Fact]
    public void Excluded_apps_are_not_recorded()
    {
        _world.Store.AddExcludedApp("1Password.exe", "1Password");
        Assert.Equal(CaptureResult.Excluded, _world.Copy("hunter2", new SourceApp("1password.exe", "1Password")));
        Assert.Equal(0, _world.Store.CountClips());
    }

    [Fact]
    public void Detected_secrets_never_reach_the_file_in_the_clear()
    {
        Assert.Equal(CaptureResult.AddedSecure, _world.Copy(AwsKey));

        Assert.True(Newest.IsSecure);
        Assert.Equal("AKIA****", Newest.PreviewText);
        Assert.Equal("AWS Key", Newest.SecureLabel);
        Assert.Null(_world.Store.GetClipContent(Newest.Id));
        Assert.False(_world.FileContains(AwsKey));
    }

    [Fact]
    public void Secret_detection_can_be_turned_off()
    {
        _world.Settings.AutoDetectSensitive = false;
        Assert.Equal(CaptureResult.Added, _world.Copy(AwsKey));
        Assert.False(Newest.IsSecure);
    }

    [Fact]
    public void Two_secrets_with_the_same_mask_are_both_kept()
    {
        _world.Copy(AwsKey);
        _world.Copy("AKIAIOSFODNN7EXAMPL2");
        Assert.Equal(2, _world.Store.CountClips());
    }

    [Fact]
    public void The_limit_drops_the_oldest_but_keeps_pinned_and_secure_clips()
    {
        _world.Settings.HistoryLimit = 100;
        _world.Copy("pinned");
        _world.Store.SetPinned(Newest.Id, true);
        _world.Copy(AwsKey);
        for (var i = 0; i < 120; i++) _world.Copy($"clip number {i}");

        var clips = _world.Store.GetClips();
        Assert.Equal(100, clips.Count);
        Assert.Contains(clips, clip => clip.PreviewText == "pinned");
        Assert.Contains(clips, clip => clip.IsSecure);
        Assert.DoesNotContain(clips, clip => clip.PreviewText == "clip number 21");
        Assert.Contains(clips, clip => clip.PreviewText == "clip number 22");
    }

    [Fact]
    public void Empty_clipboard_is_ignored() => Assert.Equal(CaptureResult.Ignored, _world.Copy(new RawClipboard()));
}
