using System.Text;

namespace DotRack.Core.Configuration;

/// <summary>
/// Detects sensitive configuration keys and masks their values with a fixed-length placeholder
/// so secret lengths and contents are not exposed unless explicitly revealed.
/// </summary>
public static class SensitiveConfigMasker
{
    /// <summary>Fixed-length mask string (never leaks secret length).</summary>
    public const string MaskValue = "********";

    private static readonly string[] SensitiveSubstrings =
    [
        "token",
        "password",
        "passwd",
        "secret",
        "apikey",
        "api_key",
        "api-key",
        "connectionstring",
        "connection_string",
        "connection-string",
        "privatekey",
        "private_key",
        "private-key",
        "credential",
    ];

    /// <summary>
    /// Determines whether <paramref name="key"/> represents a sensitive configuration setting.
    /// Avoids false positives on ordinary keys such as <c>path</c>, <c>filePath</c>, <c>compat</c>, or <c>pattern</c>.
    /// </summary>
    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        foreach (var sensitive in SensitiveSubstrings)
        {
            if (key.Contains(sensitive, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // Check standalone word segments (splitting separators and camelCase boundaries) for "pat".
        foreach (var word in SplitWords(key))
        {
            if (string.Equals(word, "pat", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <see cref="MaskValue"/> when <paramref name="key"/> is sensitive and <paramref name="reveal"/> is <see langword="false"/>;
    /// otherwise returns the original <paramref name="value"/>.
    /// </summary>
    public static string MaskIfSensitive(string key, string value, bool reveal, out bool isMasked)
    {
        if (!reveal && IsSensitiveKey(key))
        {
            isMasked = true;
            return MaskValue;
        }

        isMasked = false;
        return value;
    }

    private static IEnumerable<string> SplitWords(string key)
    {
        var current = new StringBuilder();
        for (var i = 0; i < key.Length; i++)
        {
            var c = key[i];
            if (!char.IsLetterOrDigit(c))
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }

                continue;
            }

            // Split camelCase boundary (lowercase/digit followed by uppercase, or acronym followed by uppercase+lowercase)
            if (current.Length > 0 && char.IsUpper(c))
            {
                var prev = current[^1];
                var nextIsLower = i + 1 < key.Length && char.IsLower(key[i + 1]);
                if (char.IsLower(prev) || char.IsDigit(prev) || (char.IsUpper(prev) && nextIsLower))
                {
                    yield return current.ToString();
                    current.Clear();
                }
            }

            current.Append(c);
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }
}
