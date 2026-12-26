using System.Security.Cryptography;
using System.Text;
using ClipperZero.Core;

namespace ClipperZero.Core.Tests;

public sealed class SecureItemsTests : IDisposable
{
    private readonly TestWorld _world = new();

    public void Dispose() => _world.Dispose();

    private PanelItem First => _world.Panel.Items[0];

    [Fact]
    public async Task Marking_a_clip_secure_removes_the_clear_text_and_can_be_undone()
    {
        _world.Copy(new RawClipboard { Text = "my private note", Rtf = Encoding.ASCII.GetBytes("{rtf private}") });

        await _world.Panel.ToggleSecureAsync();
        Assert.True(First.IsSecure);
        Assert.Equal("my p****", First.Clip!.PreviewText);
        Assert.Equal("Manual", First.Clip.SecureLabel);
        Assert.False(_world.FileContains("my private note"));
        Assert.False(_world.FileContains("{rtf private}"));

        await _world.Panel.ToggleSecureAsync();
        var content = _world.Store.GetClipContent(First.Id)!;
        Assert.False(First.IsSecure);
        Assert.Equal(ClipContentType.RichText, content.ContentType);
        Assert.Equal("my private note", content.PlainText);
        Assert.Equal("{rtf private}", Encoding.ASCII.GetString(content.Content));
    }

    [Fact]
    public async Task An_image_gets_its_thumbnail_back_when_it_is_no_longer_secure()
    {
        _world.Copy(new RawClipboard { Png = [1, 2, 3] });
        await _world.Panel.ToggleSecureAsync();
        Assert.Null(First.Clip!.Thumbnail);
        await _world.Panel.ToggleSecureAsync();
        Assert.NotNull(First.Clip!.Thumbnail);
    }

    [Fact]
    public async Task Secure_content_needs_authentication()
    {
        _world.Copy("AKIAIOSFODNN7EXAMPLE");

        _world.Authenticator.Allow = false;
        Assert.Null(await _world.Secure.ReadAsync(First));
        await _world.Panel.ToggleSecureAsync();
        Assert.True(First.IsSecure);

        _world.Authenticator.Allow = true;
        var write = await _world.Secure.ReadAsync(First);
        Assert.Equal("AKIAIOSFODNN7EXAMPLE", write!.Content.PlainText);
        Assert.True(write.IsSensitive);
    }

    [Fact]
    public async Task Ordinary_content_does_not_ask()
    {
        _world.Copy("hello");
        Assert.False((await _world.Secure.ReadAsync(First))!.IsSensitive);
        Assert.Equal(0, _world.Authenticator.Calls);
    }

    [Fact]
    public async Task Snippets_can_be_secured_and_restored()
    {
        _world.Panel.Segment = PanelSegment.Snippets;
        _world.Store.AddSnippet("Door", "code 4711");

        await _world.Panel.ToggleSecureAsync();
        Assert.True(First.IsSecure);
        Assert.Equal("", First.Snippet!.Value);
        Assert.False(_world.FileContains("code 4711"));
        Assert.Equal("code 4711", (await _world.Secure.ReadAsync(First))!.Content.PlainText);

        await _world.Panel.ToggleSecureAsync();
        Assert.Equal("code 4711", First.Snippet!.Value);
    }

    [Fact]
    public async Task Secure_clips_expire_unless_they_are_pinned()
    {
        _world.Copy("keep me");
        _world.Panel.TogglePin();
        await _world.Panel.ToggleSecureAsync();
        _world.Copy("AKIAIOSFODNN7EXAMPLE");

        _world.Clock.Advance(TimeSpan.FromHours(23));
        _world.Store.DeleteExpiredClips();
        Assert.Equal(2, _world.Store.CountClips());

        _world.Clock.Advance(TimeSpan.FromHours(2));
        _world.Store.DeleteExpiredClips();
        Assert.Equal("keep****", Assert.Single(_world.Store.GetClips()).PreviewText);
    }

    [Fact]
    public async Task The_cooldown_asks_again_after_a_minute()
    {
        var cooldown = new CooldownAuthenticator(_world.Authenticator, _world.Clock);

        _world.Authenticator.Allow = false;
        Assert.False(await cooldown.AuthenticateAsync(""));
        _world.Authenticator.Allow = true;
        Assert.True(await cooldown.AuthenticateAsync(""));
        _world.Clock.Advance(TimeSpan.FromSeconds(59));
        Assert.True(await cooldown.AuthenticateAsync(""));
        Assert.Equal(2, _world.Authenticator.Calls);
        _world.Clock.Advance(TimeSpan.FromSeconds(2));
        await cooldown.AuthenticateAsync("");
        Assert.Equal(3, _world.Authenticator.Calls);
    }

    [Fact]
    public void Encryption_survives_a_restart_and_rejects_changed_data()
    {
        var sealedData = _world.Secrets.Encrypt("secret"u8.ToArray());
        var afterRestart = new SecretBox(Path.Combine(_world.Folder, "key"), new TestWorld.XorProtector());
        Assert.Equal("secret"u8.ToArray(), afterRestart.Decrypt(sealedData));

        sealedData[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => afterRestart.Decrypt(sealedData));
    }

    [Theory]
    [InlineData("eyJhbGciOi.eyJzdWIiOi", "JWT Token")]
    [InlineData("sk-abcdefghijklmnopqrstuvwx", "OpenAI Key")]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz0123456789", "GitHub Token")]
    [InlineData("glpat-abcdefghijklmnopqrst", "GitLab Token")]
    [InlineData("Authorization: Bearer abcdefghijklmnopqrstuvwxyz", "Bearer Token")]
    [InlineData("-----BEGIN OPENSSH PRIVATE KEY-----", "Private Key")]
    [InlineData("postgres://user:pass@host/db", "Connection String")]
    [InlineData("API_KEY=a\r\nDB_PASSWORD=b\r\nMY_SECRET=c", "Environment Variables")]
    [InlineData("API_KEY=a\nDB_PASSWORD=b", null)]
    [InlineData("nothing special", null)]
    public void Secrets_are_recognised(string text, string? label) =>
        Assert.Equal(label, SensitiveContentDetector.Detect(text)?.Label);

    [Theory]
    [InlineData(@"C:\site\.env")]
    [InlineData(@"C:\keys\AuthKey.P8")]
    public void Key_files_are_recognised(string path) =>
        Assert.Equal("Sensitive File", SensitiveContentDetector.Detect("any", [@"C:\readme.md", path])?.Label);

    [Theory]
    [InlineData("password", "pass****")]
    [InlineData("abcd", "****")]
    [InlineData("first line\r\nsecond", "firs****")]
    [InlineData("👩‍💻👩‍💻👩‍💻👩‍💻👩‍💻", "👩‍💻👩‍💻👩‍💻👩‍💻****")]
    public void Masks_show_four_characters(string text, string expected) =>
        Assert.Equal(expected, SensitiveContentDetector.Mask(text));
}
