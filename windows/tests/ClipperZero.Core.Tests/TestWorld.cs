using System.Text;
using ClipperZero.Core;

namespace ClipperZero.Core.Tests;

/// <summary>The core wired together on a temporary folder, with a clock and an authenticator under test control.</summary>
public sealed class TestWorld : IDisposable
{
    public TestWorld()
    {
        Directory.CreateDirectory(Folder);
        Store = ClipStore.Open(DatabasePath, Clock);
        Secrets = new SecretBox(Path.Combine(Folder, "key"), new XorProtector());
        Secure = new SecureItems(Store, Secrets, Authenticator, Settings, MakeThumbnail, Clock);
        Capture = new CaptureService(Store, Secure, Settings, MakeThumbnail, Clock);
        Panel = new PanelViewModel(Store, Secure);
        Store.Changed += Panel.Refresh;
    }

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "clipper-zero-tests", Guid.NewGuid().ToString("N"));
    public string DatabasePath => Path.Combine(Folder, "clips.db");
    public ManualClock Clock { get; } = new();
    public FakeAuthenticator Authenticator { get; } = new();
    public AppSettings Settings { get; } = new();
    public ClipStore Store { get; }
    public SecretBox Secrets { get; }
    public SecureItems Secure { get; }
    public CaptureService Capture { get; }
    public PanelViewModel Panel { get; }

    public CaptureResult Copy(string text, SourceApp? source = null) => Copy(new RawClipboard { Text = text }, source);

    public CaptureResult Copy(RawClipboard raw, SourceApp? source = null)
    {
        Clock.Advance(TimeSpan.FromSeconds(5));
        return Capture.Capture(raw, source);
    }

    /// <summary>True if the text can be found anywhere in the database file.</summary>
    public bool FileContains(string text)
    {
        using var stream = new FileStream(DatabasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0;
    }

    public void Dispose()
    {
        Store.Dispose();
        Directory.Delete(Folder, recursive: true);
    }

    private static byte[] MakeThumbnail(byte[] image) => [.. "thumb:"u8, .. image];

    public sealed class XorProtector : IKeyProtector
    {
        public byte[] Protect(byte[] data) => [.. data.Select(value => (byte)(value ^ 0x5A))];
        public byte[] Unprotect(byte[] data) => Protect(data);
    }
}

public sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

public sealed class FakeAuthenticator : IAuthenticator
{
    public bool Allow { get; set; } = true;
    public int Calls { get; private set; }

    public Task<bool> AuthenticateAsync(string reason)
    {
        Calls++;
        return Task.FromResult(Allow);
    }
}
