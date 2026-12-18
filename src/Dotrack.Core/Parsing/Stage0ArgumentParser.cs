using Dotrack.Abstractions.Output;

namespace Dotrack.Core.Parsing;

/// <summary>
/// Performs lightweight Stage 0 early parsing of host bootstrap switches and environment variables
/// before constructing the full command tree or initializing the plugin runtime.
/// </summary>
public static class Stage0ArgumentParser
{
    /// <summary>
    /// Parses host bootstrap options from <paramref name="args"/> and environment variables.
    /// </summary>
    /// <param name="args">The raw command-line arguments.</param>
    /// <param name="getEnvironmentVariable">Optional environment variable lookup delegate for testability.</param>
    /// <param name="environmentVariablePrefix">The host environment variable prefix (for example, <c>"DOTRACK_"</c>).</param>
    /// <returns>The extracted <see cref="Stage0ParseResult"/>.</returns>
    public static Stage0ParseResult Parse(
        IReadOnlyList<string> args,
        Func<string, string?>? getEnvironmentVariable = null,
        string environmentVariablePrefix = "DOTRACK_")
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentVariablePrefix);

        var envLookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var prefix = environmentVariablePrefix.EndsWith('_')
            ? environmentVariablePrefix
            : $"{environmentVariablePrefix}_";

        var noPlugin = ParseTruthy(envLookup($"{prefix}NO_PLUGIN"));
        var isVerbose = ParseTruthy(envLookup($"{prefix}VERBOSE"));
        var profile = NormalizeNonEmpty(envLookup($"{prefix}PROFILE"));
        OutputFormat? envFormat = TryParseOutputFormat(envLookup($"{prefix}OUTPUT"), out var parsedEnvFormat)
            ? parsedEnvFormat
            : null;

        var hasCliNoPlugin = false;
        var hasCliProfile = false;
        var hasCliVerbose = false;
        OutputFormat? explicitOutputFormatOption = null;
        OutputFormat? globalOutputOption = null;
        string? firstCommandToken = null;
        var isHelpRequested = false;
        var isVersionRequested = false;

        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            if (string.Equals(token, "--", StringComparison.Ordinal))
            {
                break;
            }

            if (IsHelpToken(token))
            {
                isHelpRequested = true;
                continue;
            }

            if (string.Equals(token, "--version", StringComparison.Ordinal))
            {
                isVersionRequested = true;
                continue;
            }

            if (TryMatchBooleanOption(args, ref i, GlobalOptionNames.NoPlugin, out var cliNoPluginValue))
            {
                noPlugin = cliNoPluginValue;
                hasCliNoPlugin = true;
                continue;
            }

            if (TryMatchBooleanOption(args, ref i, GlobalOptionNames.Verbose, out var cliVerboseValue))
            {
                isVerbose = cliVerboseValue;
                hasCliVerbose = true;
                continue;
            }

            if (TryMatchValueOption(args, ref i, GlobalOptionNames.Profile, out var cliProfile))
            {
                if (!string.IsNullOrWhiteSpace(cliProfile))
                {
                    profile = cliProfile.Trim();
                    hasCliProfile = true;
                }

                continue;
            }

            if (TryMatchValueOption(args, ref i, GlobalOptionNames.OutputFormat, out var cliOutputFormat))
            {
                if (TryParseOutputFormat(cliOutputFormat, out var parsedFormat))
                {
                    explicitOutputFormatOption = parsedFormat;
                }

                continue;
            }

            if (TryMatchValueOption(args, ref i, GlobalOptionNames.Output, out var cliOutput))
            {
                // Stage 0 only interprets --output as OutputFormat when its value is text|json;
                // subcommands declaring their own --output <file> remain unaffected.
                if (TryParseOutputFormat(cliOutput, out var parsedFormat))
                {
                    globalOutputOption = parsedFormat;
                }

                continue;
            }

            if (firstCommandToken is null && !token.StartsWith('-'))
            {
                firstCommandToken = token;
            }
        }

        var resolvedFormat = explicitOutputFormatOption ?? globalOutputOption ?? envFormat;
        var hasCliFormat = explicitOutputFormatOption.HasValue || globalOutputOption.HasValue;

        return new Stage0ParseResult
        {
            NoPlugin = noPlugin,
            HasCliNoPlugin = hasCliNoPlugin,
            Profile = profile,
            HasCliProfile = hasCliProfile,
            OutputFormat = resolvedFormat,
            HasCliOutputFormat = hasCliFormat,
            IsVerbose = isVerbose,
            HasCliVerbose = hasCliVerbose,
            FirstCommandToken = firstCommandToken,
            IsHelpRequested = isHelpRequested,
            IsVersionRequested = isVersionRequested,
        };
    }

    internal static bool TryParseOutputFormat(string? raw, out OutputFormat format)
    {
        if (string.Equals(raw?.Trim(), "text", StringComparison.OrdinalIgnoreCase))
        {
            format = OutputFormat.Text;
            return true;
        }

        if (string.Equals(raw?.Trim(), "json", StringComparison.OrdinalIgnoreCase))
        {
            format = OutputFormat.Json;
            return true;
        }

        format = default;
        return false;
    }

    private static bool IsHelpToken(string token)
    {
        return string.Equals(token, "-h", StringComparison.Ordinal) ||
               string.Equals(token, "-?", StringComparison.Ordinal) ||
               string.Equals(token, "--help", StringComparison.Ordinal);
    }

    private static bool TryMatchBooleanOption(
        IReadOnlyList<string> args,
        ref int index,
        string optionName,
        out bool value)
    {
        var token = args[index];
        if (string.Equals(token, optionName, StringComparison.Ordinal))
        {
            if (index + 1 < args.Count && TryParseBooleanLiteral(args[index + 1], out var explicitBool))
            {
                index++;
                value = explicitBool;
                return true;
            }

            value = true;
            return true;
        }

        if (TryExtractInlineValue(token, optionName, out var inlineValue))
        {
            value = TryParseBooleanLiteral(inlineValue, out var parsed) ? parsed : true;
            return true;
        }

        value = false;
        return false;
    }

    private static bool TryMatchValueOption(
        IReadOnlyList<string> args,
        ref int index,
        string optionName,
        out string? value)
    {
        var token = args[index];
        if (string.Equals(token, optionName, StringComparison.Ordinal))
        {
            if (index + 1 < args.Count &&
                !string.Equals(args[index + 1], "--", StringComparison.Ordinal) &&
                !IsKnownHostOptionToken(args[index + 1]))
            {
                index++;
                value = args[index];
                return true;
            }

            value = null;
            return true;
        }

        if (TryExtractInlineValue(token, optionName, out var inlineValue))
        {
            value = inlineValue;
            return true;
        }

        value = null;
        return false;
    }

    private static bool IsKnownHostOptionToken(string token)
    {
        return IsHelpToken(token) ||
               string.Equals(token, "--version", StringComparison.Ordinal) ||
               string.Equals(token, GlobalOptionNames.NoPlugin, StringComparison.Ordinal) ||
               string.Equals(token, GlobalOptionNames.Verbose, StringComparison.Ordinal) ||
               string.Equals(token, GlobalOptionNames.Profile, StringComparison.Ordinal) ||
               string.Equals(token, GlobalOptionNames.Output, StringComparison.Ordinal) ||
               string.Equals(token, GlobalOptionNames.OutputFormat, StringComparison.Ordinal);
    }

    private static bool TryExtractInlineValue(string token, string optionName, out string value)
    {
        if (token.Length > optionName.Length + 1 &&
            token.StartsWith(optionName, StringComparison.Ordinal) &&
            (token[optionName.Length] == '=' || token[optionName.Length] == ':'))
        {
            value = token[(optionName.Length + 1)..];
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryParseBooleanLiteral(string? raw, out bool value)
    {
        if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase))
        {
            value = true;
            return true;
        }

        if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase))
        {
            value = false;
            return true;
        }

        value = false;
        return false;
    }

    internal static bool ParseTruthy(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        return string.Equals(trimmed, "1", StringComparison.Ordinal) ||
               string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, "yes", StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeNonEmpty(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
