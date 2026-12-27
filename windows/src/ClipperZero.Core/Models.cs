namespace ClipperZero.Core;

public enum ClipContentType
{
    Text,
    RichText,
    Image,
    File,
    Color,
    Link,
}

/// <summary>
/// A history entry as shown in lists. The full content is fetched separately with
/// <see cref="ClipStore.GetClipContent"/> so that listing never loads large images.
/// </summary>
public sealed record Clip
{
    public required Guid Id { get; init; }
    public required ClipContentType ContentType { get; init; }

    /// <summary>The start of the plain text. For secure clips this is the masked preview.</summary>
    public string? PreviewText { get; init; }
    public string? SourceAppName { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public bool IsPinned { get; init; }
    public byte[]? Thumbnail { get; init; }
    public bool IsSecure { get; init; }
    public string? SecureLabel { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
}

/// <summary>A clip about to be stored.</summary>
public sealed record NewClip(ClipContentType ContentType, byte[] Content, string? PlainText)
{
    public string? SourceAppId { get; init; }
    public string? SourceAppName { get; init; }
    public byte[]? Thumbnail { get; init; }
}

/// <summary>Content and full plain text of a clip, in the clear.</summary>
public sealed record ClipContent(ClipContentType ContentType, byte[] Content, string? PlainText);

/// <summary>What replaces the clear content when a clip becomes secure.</summary>
public sealed record SecureEnvelope(
    byte[] EncryptedContent,
    byte[]? EncryptedText,
    string MaskedPreview,
    string Label,
    DateTimeOffset? ExpiresAt);

public sealed record Snippet
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Empty when <see cref="IsSecure"/> is true.</summary>
    public required string Value { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required int SortOrder { get; init; }
    public bool IsSecure { get; init; }
}

/// <param name="AppId">Lower-case executable file name, for example <c>1password.exe</c>.</param>
public sealed record ExcludedApp(string AppId, string Name);

/// <param name="AppId">Lower-case executable file name.</param>
public sealed record SourceApp(string AppId, string Name);
