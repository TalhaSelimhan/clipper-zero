using System.Globalization;
using System.Text.RegularExpressions;

namespace ClipperZero.Core;

public sealed record SensitiveMatch(string Label, string MaskedPreview);

/// <summary>Port of the macOS app's detector. Keep the patterns in step with SensitiveContentDetector.swift.</summary>
public static partial class SensitiveContentDetector
{
    private static readonly HashSet<string> SensitiveExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".env", ".p8", ".pem", ".key", ".pfx", ".p12" };

    private static readonly (string Label, Func<string, bool> Matches)[] Patterns =
    [
        ("JWT Token", text => Jwt().IsMatch(text)),
        ("OpenAI Key", text => OpenAiKey().IsMatch(text)),
        ("AWS Key", text => AwsKey().IsMatch(text)),
        ("GitHub Token", text => GitHubToken().IsMatch(text)),
        ("GitLab Token", text => GitLabToken().IsMatch(text)),
        ("Bearer Token", text => BearerToken().IsMatch(text)),
        ("Private Key", text => PrivateKey().IsMatch(text)),
        ("Connection String", text => ConnectionString().IsMatch(text)),
        ("Environment Variables", IsEnvContent),
    ];

    public static SensitiveMatch? Detect(string? plainText, IReadOnlyList<string>? filePaths = null)
    {
        foreach (var path in filePaths ?? [])
        {
            // GetExtension(".env") is ".env", so bare dotfiles are covered as well.
            if (SensitiveExtensions.Contains(Path.GetExtension(path)))
                return new SensitiveMatch("Sensitive File", Mask(FileList.NameOf(path)));
        }

        if (string.IsNullOrEmpty(plainText)) return null;

        foreach (var (label, matches) in Patterns)
        {
            if (matches(plainText)) return new SensitiveMatch(label, Mask(plainText));
        }
        return null;
    }

    public static string Mask(string text, int visibleChars = 4)
    {
        var lineEnd = text.AsSpan().IndexOfAny('\r', '\n');
        var firstLine = new StringInfo(lineEnd < 0 ? text : text[..lineEnd]);
        return firstLine.LengthInTextElements > visibleChars
            ? firstLine.SubstringByTextElements(0, visibleChars) + "****"
            : "****";
    }

    private static bool IsEnvContent(string text) =>
        text.Split('\n').Count(line => EnvLine().IsMatch(line) && SensitiveEnvKey().IsMatch(line)) >= 3;

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]+\.eyJ[A-Za-z0-9_-]+")]
    private static partial Regex Jwt();

    [GeneratedRegex(@"sk-[a-zA-Z0-9]{20,}")]
    private static partial Regex OpenAiKey();

    [GeneratedRegex(@"AKIA[0-9A-Z]{16}")]
    private static partial Regex AwsKey();

    [GeneratedRegex(@"(gh[ps]_[a-zA-Z0-9]{36}|gho_[a-zA-Z0-9]+|github_pat_[a-zA-Z0-9_]+)")]
    private static partial Regex GitHubToken();

    [GeneratedRegex(@"glpat-[a-zA-Z0-9\-]{20,}")]
    private static partial Regex GitLabToken();

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9._~+/=-]{20,}")]
    private static partial Regex BearerToken();

    [GeneratedRegex(@"-----BEGIN\s+(RSA |EC |DSA |OPENSSH )?PRIVATE KEY-----")]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"(postgres|mysql|mongodb|redis|amqp)://\S+")]
    private static partial Regex ConnectionString();

    [GeneratedRegex(@"^[A-Z_]+=\S+")]
    private static partial Regex EnvLine();

    [GeneratedRegex(@"(SECRET|TOKEN|PASSWORD|API_KEY|PRIVATE)")]
    private static partial Regex SensitiveEnvKey();
}
