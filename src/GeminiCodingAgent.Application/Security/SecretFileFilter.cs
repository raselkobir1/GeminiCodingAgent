using System.Text;
using System.Text.RegularExpressions;
using GeminiCodingAgent.Application.Options;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Application.Security;

/// <summary>
/// Matches workspace-relative paths ('/' separated) against the secret deny list.
/// A pattern without '/' matches any single folder or file name anywhere in the path;
/// a pattern with '/' matches consecutive names anywhere; a trailing "/**" also matches everything inside.
/// </summary>
public sealed class SecretFileFilter
{
    private readonly Regex[] _patterns;

    public SecretFileFilter(IOptions<WorkspaceOptions> options)
        : this(WorkspaceDefaults.SecretPatterns.Concat(options.Value.AdditionalSecretPatterns))
    {
    }

    internal SecretFileFilter(IEnumerable<string> patterns) =>
        _patterns = [.. patterns.Where(p => !string.IsNullOrWhiteSpace(p)).Select(ToRegex)];

    public bool IsSecret(string relativePath)
    {
        var path = relativePath.Replace('\\', '/').Trim('/');
        return path.Length > 0 && _patterns.Any(p => p.IsMatch(path));
    }

    internal static Regex ToRegex(string pattern)
    {
        var p = pattern.Trim().Replace('\\', '/').Trim('/');
        var matchesInside = p.EndsWith("/**", StringComparison.Ordinal);
        if (matchesInside)
        {
            p = p[..^3];
        }

        var body = new StringBuilder();
        foreach (var c in p)
        {
            body.Append(c switch
            {
                '*' => "[^/]*",
                '?' => "[^/]",
                _ => Regex.Escape(c.ToString()),
            });
        }

        // Anchored to whole names: start of path or after '/', end of path or before '/'.
        var regex = $"(^|/){body}" + (matchesInside ? "(/.*)?$" : "(/|$)");
        return new Regex(regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }
}
