using System.Text.Json;

namespace ClipperZero.Core;

/// <summary>How a file clip stores its paths, and how it is named in lists.</summary>
public static class FileList
{
    public static byte[] Encode(IReadOnlyList<string> paths) => JsonSerializer.SerializeToUtf8Bytes(paths);

    public static IReadOnlyList<string> Decode(byte[] content) =>
        JsonSerializer.Deserialize<string[]>(content) ?? [];

    public static string Describe(IReadOnlyList<string> paths) =>
        paths.Count == 1 ? NameOf(paths[0]) : $"{paths.Count} files";

    /// <summary>Last component of a Windows path. A drive root such as <c>C:\</c> is returned as it is.</summary>
    public static string NameOf(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var name = trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.Length == 0 || name.EndsWith(':') ? path : name;
    }
}
