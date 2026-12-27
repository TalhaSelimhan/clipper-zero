using System.Diagnostics;
using System.Security.Cryptography;

namespace ClipperZero.Core;

public enum CaptureResult
{
    Ignored,
    Excluded,
    MovedToTop,
    Added,
    AddedSecure,
}

/// <summary>Turns a clipboard change into a history entry.</summary>
public sealed class CaptureService(
    ClipStore store,
    SecureItems secureItems,
    AppSettings settings,
    Func<byte[], byte[]?> makeThumbnail,
    TimeProvider? time = null)
{
    // Windows apps often announce one copy several times. The macOS pasteboard does not.
    private static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private (byte[] Hash, DateTimeOffset At)? _last;

    public bool IsExcluded(IEnumerable<SourceApp> apps) => apps.Any(app => store.IsExcluded(app.AppId));

    public CaptureResult Capture(RawClipboard raw, SourceApp? source)
    {
        if (source is not null && store.IsExcluded(source.AppId)) return CaptureResult.Excluded;
        if (ContentClassifier.Classify(raw) is not { } content) return CaptureResult.Ignored;
        if (IsRepeat(content)) return CaptureResult.Ignored;

        var match = settings.AutoDetectSensitive ? SensitiveContentDetector.Detect(content.PlainText, raw.Files) : null;

        // File clips are not merged by name, and neither are secrets, because two different ones can look the same.
        if (match is null && content.ContentType != ClipContentType.File && content.PlainText is { } text
            && store.FindClip(content.ContentType, text) is { } existing)
        {
            store.TouchClip(existing);
            return CaptureResult.MovedToTop;
        }

        var clip = new NewClip(content.ContentType, content.Content, content.PlainText)
        {
            SourceAppId = source?.AppId,
            SourceAppName = source?.Name,
        };

        if (match is null)
        {
            store.AddClip(content.ContentType == ClipContentType.Image
                ? clip with { Thumbnail = makeThumbnail(content.Content) }
                : clip);
        }
        else
        {
            try
            {
                store.AddClip(clip, secureItems.Seal(content, match.Label, match.MaskedPreview, expires: true));
            }
            catch (CryptographicException error)
            {
                // Never fall back to storing a detected secret in the clear.
                Trace.TraceError($"Secret was not saved because it could not be encrypted: {error.Message}");
                return CaptureResult.Ignored;
            }
        }

        store.EnforceHistoryLimit(settings.HistoryLimit);
        return match is null ? CaptureResult.Added : CaptureResult.AddedSecure;
    }

    private bool IsRepeat(ClipContent content)
    {
        var now = _time.GetUtcNow();
        var hash = SHA256.HashData(content.Content);
        var isRepeat = _last is { } last && now - last.At < RepeatWindow && hash.AsSpan().SequenceEqual(last.Hash);
        _last = (hash, now);
        return isRepeat;
    }
}
