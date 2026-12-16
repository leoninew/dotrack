using DotRack.Abstractions.Commands;
using DotRack.Plugins.Installation;
using DotRack.Plugins.Sources;

namespace DotRack.Plugins.Commands;

internal static class PluginCommandSecretHelper
{
    public static (string? Secret, string? Provenance) ReadExplicitSecret(
        bool passwordStdin,
        string? passwordEnv,
        ISourceInputProvider inputProvider,
        string commandName)
    {
        if (passwordStdin && !string.IsNullOrWhiteSpace(passwordEnv))
        {
            throw new CommandUsageException(
                "Specify either '--password-stdin' or '--password-env', not both.",
                commandName,
                "--password-stdin");
        }

        if (passwordStdin)
        {
            var raw = inputProvider.StandardInput.ReadToEnd();
            var secret = raw.TrimEnd('\r', '\n');
            if (string.IsNullOrEmpty(secret))
            {
                throw new PluginOperationException("No secret was provided on standard input for '--password-stdin'.");
            }

            return (secret, "CommandLine(--password-stdin)");
        }

        if (!string.IsNullOrWhiteSpace(passwordEnv))
        {
            var envName = passwordEnv.Trim();
            var envValue = inputProvider.GetEnvironmentVariable(envName);
            if (string.IsNullOrEmpty(envValue))
            {
                throw new PluginOperationException(
                    $"Environment variable '{envName}' specified by '--password-env' is not set or empty.");
            }

            return (envValue, $"CommandLine(--password-env:{envName})");
        }

        return (null, null);
    }
}
