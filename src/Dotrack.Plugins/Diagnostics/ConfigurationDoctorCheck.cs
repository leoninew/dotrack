using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dotrack.Plugins.Diagnostics;

/// <summary>
/// Validates <c>&lt;ConfigDir&gt;/config.json</c> and the active profile file (<c>&lt;ConfigDir&gt;/profiles/&lt;profile&gt;.json</c>)
/// for valid JSON object syntax and basic schema constraints.
/// </summary>
public sealed partial class ConfigurationDoctorCheck : IDoctorCheck
{
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <inheritdoc />
    public string Category => "configuration";

    /// <inheritdoc />
    public Task<IReadOnlyList<DoctorCheckResult>> RunAsync(
        DoctorContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var results = new List<DoctorCheckResult>();

        var baseConfigPath = Path.Combine(context.Paths.ConfigDirectory, "config.json");
        var baseResult = ValidateConfigJsonFile(
            "config.base",
            "Base configuration",
            baseConfigPath,
            resetHint: $"{context.Host.CommandName} config reset --base --yes",
            out var baseActiveProfile);
        results.Add(baseResult);

        // Determine active profile precedence: --profile > <PREFIX>PROFILE > config.json activeProfile > "default"
        var prefix = context.Host.EnvironmentVariablePrefix.EndsWith('_')
            ? context.Host.EnvironmentVariablePrefix
            : $"{context.Host.EnvironmentVariablePrefix}_";

        var envProfile = context.GetEnvironmentVariable($"{prefix}PROFILE");
        var activeProfile = !string.IsNullOrWhiteSpace(context.Options.ActiveProfile)
            ? context.Options.ActiveProfile.Trim()
            : !string.IsNullOrWhiteSpace(envProfile)
                ? envProfile.Trim()
                : !string.IsNullOrWhiteSpace(baseActiveProfile)
                    ? baseActiveProfile.Trim()
                    : "default";

        if (!ProfileNameRegex().IsMatch(activeProfile))
        {
            results.Add(new DoctorCheckResult(
                Category,
                "config.profile",
                DoctorCheckStatus.Fail,
                $"Active profile name '{activeProfile}' contains invalid characters (allowed: letters, digits, '.', '_', '-').",
                Remediation: $"Set a valid profile name via '--profile <name>' or '{context.Host.CommandName} config set activeProfile default --base'.",
                Details: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["profile"] = activeProfile,
                }));
            return Task.FromResult<IReadOnlyList<DoctorCheckResult>>(results);
        }

        var profilePath = Path.Combine(context.Paths.ConfigDirectory, "profiles", $"{activeProfile}.json");
        var profileResult = ValidateConfigJsonFile(
            "config.profile",
            $"Active profile '{activeProfile}'",
            profilePath,
            resetHint: $"{context.Host.CommandName} config reset --profile {activeProfile} --yes",
            out _);
        results.Add(profileResult);

        return Task.FromResult<IReadOnlyList<DoctorCheckResult>>(results);
    }

    private DoctorCheckResult ValidateConfigJsonFile(
        string checkName,
        string label,
        string filePath,
        string resetHint,
        out string? activeProfileFromFile)
    {
        activeProfileFromFile = null;
        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["path"] = filePath,
        };

        if (!File.Exists(filePath))
        {
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Pass,
                $"{label} file '{filePath}' does not exist (defaults apply).",
                Details: details);
        }

        string raw;
        try
        {
            raw = File.ReadAllText(filePath, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"Cannot read {label.ToLowerInvariant()} file '{filePath}': {ex.Message}",
                Remediation: $"Check file permissions on '{filePath}'.",
                Details: details);
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"{label} file '{filePath}' is empty; expected a JSON object.",
                Remediation: $"Write valid JSON (for example '{{}}') to '{filePath}' or run '{resetHint}'.",
                Details: details);
        }

        try
        {
            using var doc = JsonDocument.Parse(raw, JsonOptions);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new DoctorCheckResult(
                    Category,
                    checkName,
                    DoctorCheckStatus.Fail,
                    $"{label} file '{filePath}' must contain a JSON object at the root (found {doc.RootElement.ValueKind}).",
                    Remediation: $"Replace '{filePath}' with a JSON object or run '{resetHint}'.",
                    Details: details);
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "activeProfile", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(prop.Value.GetString()))
                    {
                        return new DoctorCheckResult(
                            Category,
                            checkName,
                            DoctorCheckStatus.Fail,
                            $"{label} file '{filePath}' has an invalid 'activeProfile' value (must be a non-empty string).",
                            Remediation: $"Set 'activeProfile' to a valid profile name or run '{resetHint}'.",
                            Details: details);
                    }

                    activeProfileFromFile = prop.Value.GetString();
                }
            }

            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Pass,
                $"{label} file '{filePath}' is valid.",
                Details: details);
        }
        catch (JsonException ex)
        {
            return new DoctorCheckResult(
                Category,
                checkName,
                DoctorCheckStatus.Fail,
                $"{label} file '{filePath}' contains malformed JSON: {ex.Message}",
                Remediation: $"Fix the JSON syntax error in '{filePath}' or run '{resetHint}'.",
                Details: details);
        }
    }

    [GeneratedRegex("^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ProfileNameRegex();
}
