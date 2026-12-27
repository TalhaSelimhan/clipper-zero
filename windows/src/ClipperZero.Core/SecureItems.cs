using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace ClipperZero.Core;

public interface IAuthenticator
{
    Task<bool> AuthenticateAsync(string reason);
}

/// <summary>Asks once, then trusts the user for a minute, like the macOS app.</summary>
public sealed class CooldownAuthenticator(IAuthenticator inner, TimeProvider? time = null) : IAuthenticator
{
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private DateTimeOffset? _lastSuccess;

    public async Task<bool> AuthenticateAsync(string reason)
    {
        if (_time.GetUtcNow() - _lastSuccess < Cooldown) return true;
        if (!await inner.AuthenticateAsync(reason)) return false;
        _lastSuccess = _time.GetUtcNow();
        return true;
    }
}

/// <summary>Content on its way to the clipboard.</summary>
/// <param name="IsSensitive">Keep it out of the clipboard history and cloud sync of Windows itself.</param>
public sealed record ClipboardWrite(ClipContent Content, bool IsSensitive);

/// <summary>Encrypts, decrypts and reads items, asking the user to authenticate where that is needed.</summary>
public sealed class SecureItems(
    ClipStore store,
    SecretBox secrets,
    IAuthenticator authenticator,
    AppSettings settings,
    Func<byte[], byte[]?> makeThumbnail,
    TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public SecureEnvelope Seal(ClipContent clip, string label, string maskedPreview, bool expires) => new(
        secrets.Encrypt(clip.Content),
        clip.PlainText is null ? null : secrets.Encrypt(Encoding.UTF8.GetBytes(clip.PlainText)),
        maskedPreview,
        label,
        expires ? _time.GetUtcNow().AddSeconds(settings.SecureItemTtlSeconds) : null);

    /// <summary>The content to paste or copy, or null if it is gone or the user did not authenticate.</summary>
    public async Task<ClipboardWrite?> ReadAsync(PanelItem item)
    {
        if (!item.IsSecure)
        {
            var content = item.Clip is { } clip ? store.GetClipContent(clip.Id) : TextContent(item.Snippet!.Value);
            return content is null ? null : new ClipboardWrite(content, IsSensitive: false);
        }

        var kind = item.Clip is null ? "snippet" : "content";
        if (!await authenticator.AuthenticateAsync($"Use secure {kind}")) return null;
        return TryDecrypt(item) is { } secret ? new ClipboardWrite(secret, IsSensitive: true) : null;
    }

    public async Task ToggleSecureAsync(PanelItem item)
    {
        if (item.IsSecure)
        {
            if (!await authenticator.AuthenticateAsync("Remove secure status")) return;
            if (TryDecrypt(item) is not { } secret) return;

            if (item.Clip is null) store.MakeSnippetPlain(item.Id, secret.PlainText!);
            else
            {
                var thumbnail = secret.ContentType == ClipContentType.Image ? makeThumbnail(secret.Content) : null;
                store.MakeClipPlain(item.Id, secret.Content, secret.PlainText, thumbnail);
            }
            return;
        }

        try
        {
            if (item.Clip is null)
            {
                store.MakeSnippetSecure(item.Id, secrets.Encrypt(Encoding.UTF8.GetBytes(item.Snippet!.Value)));
            }
            else if (store.GetClipContent(item.Id) is { } content)
            {
                var masked = SensitiveContentDetector.Mask(content.PlainText ?? "");
                store.MakeClipSecure(item.Id, Seal(content, "Manual", masked, expires: !item.Clip.IsPinned));
            }
        }
        catch (CryptographicException error)
        {
            Trace.TraceError($"Could not encrypt an item: {error.Message}");
        }
    }

    private ClipContent? TryDecrypt(PanelItem item)
    {
        try
        {
            if (item.Clip is null)
            {
                return store.GetEncryptedSnippet(item.Id) is { } value
                    ? TextContent(Encoding.UTF8.GetString(secrets.Decrypt(value)))
                    : null;
            }

            if (store.GetEncryptedClip(item.Id) is not { } clip) return null;
            var text = clip.Text is null ? null : Encoding.UTF8.GetString(secrets.Decrypt(clip.Text));
            return new ClipContent(clip.ContentType, secrets.Decrypt(clip.Content), text);
        }
        catch (CryptographicException error)
        {
            Trace.TraceError($"Could not decrypt an item: {error.Message}");
            return null;
        }
    }

    private static ClipContent TextContent(string text) => new(ClipContentType.Text, Encoding.UTF8.GetBytes(text), text);
}
