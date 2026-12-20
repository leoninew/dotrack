using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Dotrack.Abstractions.Security;

namespace Dotrack.Core.Security;

/// <summary>
/// Result returned by <see cref="IKeychainProcessRunner"/> when invoking the OS keychain CLI.
/// </summary>
public sealed record KeychainProcessResult(int ExitCode, string StandardOutput, string StandardError);

/// <summary>
/// Injectable subprocess runner used by <see cref="MacOsKeychainSecretKeyring"/> to invoke <c>/usr/bin/security</c>
/// deterministically in cross-platform unit tests.
/// </summary>
public interface IKeychainProcessRunner
{
    /// <summary>Gets a value indicating whether the underlying keychain executable exists on disk.</summary>
    bool ExecutableExists(string executablePath);

    /// <summary>Runs the keychain executable synchronously with optional piped standard input.</summary>
    KeychainProcessResult Run(
        string executablePath,
        IReadOnlyList<string> arguments,
        string? standardInput = null,
        TimeSpan? timeout = null);
}

/// <summary>
/// Default OS process runner invoking <c>/usr/bin/security</c> with bounded timeout and redirected stdio.
/// </summary>
internal sealed class SystemKeychainProcessRunner : IKeychainProcessRunner
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    public static SystemKeychainProcessRunner Instance { get; } = new();

    private SystemKeychainProcessRunner()
    {
    }

    public bool ExecutableExists(string executablePath) => File.Exists(executablePath);

    public KeychainProcessResult Run(
        string executablePath,
        IReadOnlyList<string> arguments,
        string? standardInput = null,
        TimeSpan? timeout = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            RedirectStandardInput = standardInput is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)
            ?? throw new SecretStoreException($"Failed to launch keychain executable '{executablePath}'.");

        if (standardInput is not null)
        {
            process.StandardInput.Write(standardInput);
            process.StandardInput.Flush();
            process.StandardInput.Close();
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        var effectiveTimeout = timeout ?? DefaultTimeout;
        if (!process.WaitForExit((int)Math.Clamp(effectiveTimeout.TotalMilliseconds, 500, int.MaxValue)))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Best-effort timeout kill.
            }

            throw new SecretStoreException($"Keychain command timed out after {effectiveTimeout.TotalSeconds:0.#}s.");
        }

        var stdout = stdoutTask.GetAwaiter().GetResult();
        var stderr = stderrTask.GetAwaiter().GetResult();
        return new KeychainProcessResult(process.ExitCode, stdout, stderr);
    }
}

/// <summary>
/// Factory selecting the default OS <see cref="ISecretKeyring"/> for the current host platform.
/// </summary>
internal static class PlatformSecretKeyring
{
    public static ISecretKeyring CreateDefault()
    {
        if (OperatingSystem.IsMacOS())
        {
            return MacOsKeychainSecretKeyring.Default;
        }

        return UnavailableSecretKeyring.Instance;
    }
}

/// <summary>
/// Native macOS Keychain <see cref="ISecretKeyring"/> backed by <c>/usr/bin/security</c>.
/// Stores secrets via interactive stdin (<c>security -i</c>) wrapped in a pure-ASCII <c>dtk1:&lt;base64url&gt;</c>
/// envelope so secret material never appears in process <c>argv</c> (<c>ps</c>) and survives arbitrary UTF-8,
/// quotes, and newlines without Apple hex-encoding ambiguity.
/// </summary>
public sealed partial class MacOsKeychainSecretKeyring : ISecretKeyring
{
    /// <summary>Canonical path to the macOS <c>security</c> CLI.</summary>
    public const string SecurityExecutablePath = "/usr/bin/security";

    internal const string EnvelopePrefix = "dtk1:";
    private const int ErrSecItemNotFound = 44;

    private readonly IKeychainProcessRunner _runner;
    private readonly bool _isMacOs;
    private readonly Lazy<bool> _availability;

    /// <summary>Gets a shared default instance for macOS hosts.</summary>
    public static MacOsKeychainSecretKeyring Default { get; } = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="MacOsKeychainSecretKeyring"/> class.
    /// </summary>
    public MacOsKeychainSecretKeyring(
        IKeychainProcessRunner? runner = null,
        bool? simulateMacOs = null)
    {
        _runner = runner ?? SystemKeychainProcessRunner.Instance;
        _isMacOs = simulateMacOs ?? OperatingSystem.IsMacOS();
        _availability = new Lazy<bool>(ProbeAvailability, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <inheritdoc />
    public bool IsAvailable => _availability.Value;

    /// <inheritdoc />
    public void SetSecret(string serviceName, string accountName, string secretValue)
    {
        ValidateInteractiveToken(serviceName, nameof(serviceName));
        ValidateInteractiveToken(accountName, nameof(accountName));
        ArgumentNullException.ThrowIfNull(secretValue);

        var encodedSecret = EncodePayload(secretValue);
        var commandLine =
            $"add-generic-password -U -s \"{EscapeInteractiveArg(serviceName)}\" -a \"{EscapeInteractiveArg(accountName)}\" -w {encodedSecret}\n";

        KeychainProcessResult result;
        try
        {
            result = _runner.Run(SecurityExecutablePath, ["-i"], standardInput: commandLine);
        }
        catch (SecretStoreException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new SecretStoreException(
                $"macOS Keychain failed to store secret '{accountName}' in service '{serviceName}': {ex.Message}",
                ex);
        }

        if (result.ExitCode != 0 || !string.IsNullOrWhiteSpace(result.StandardError))
        {
            var reason = string.IsNullOrWhiteSpace(result.StandardError)
                ? $"exit code {result.ExitCode}"
                : result.StandardError.Trim();
            throw new SecretStoreException(
                $"macOS Keychain rejected storing secret '{accountName}' in service '{serviceName}': {reason}");
        }
    }

    /// <inheritdoc />
    public string? TryGetSecret(string serviceName, string accountName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountName);

        KeychainProcessResult result;
        try
        {
            result = _runner.Run(
                SecurityExecutablePath,
                ["find-generic-password", "-s", serviceName, "-a", accountName, "-w"]);
        }
        catch (Exception ex) when (ex is not SecretStoreException)
        {
            throw new SecretStoreException(
                $"macOS Keychain failed to read secret '{accountName}' in service '{serviceName}': {ex.Message}",
                ex);
        }

        if (result.ExitCode == ErrSecItemNotFound)
        {
            return null;
        }

        if (result.ExitCode != 0)
        {
            var reason = string.IsNullOrWhiteSpace(result.StandardError)
                ? $"exit code {result.ExitCode}"
                : result.StandardError.Trim();
            throw new SecretStoreException(
                $"macOS Keychain failed to read secret '{accountName}' in service '{serviceName}': {reason}");
        }

        var raw = result.StandardOutput.TrimEnd('\r', '\n');
        return DecodePayload(raw);
    }

    /// <inheritdoc />
    public bool DeleteSecret(string serviceName, string accountName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountName);

        try
        {
            var result = _runner.Run(
                SecurityExecutablePath,
                ["delete-generic-password", "-s", serviceName, "-a", accountName]);
            return result.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ListAccounts(string serviceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        KeychainProcessResult result;
        try
        {
            // dump-keychain without -d reads only public item metadata (never decrypts secrets or prompts UI).
            result = _runner.Run(SecurityExecutablePath, ["dump-keychain"]);
        }
        catch
        {
            return [];
        }

        if (result.ExitCode != 0 || string.IsNullOrEmpty(result.StandardOutput))
        {
            return [];
        }

        return ParseDumpKeychainAccounts(result.StandardOutput, serviceName);
    }

    internal static string EncodePayload(string secretValue)
    {
        var bytes = Encoding.UTF8.GetBytes(secretValue);
        var b64 = Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        return EnvelopePrefix + b64;
    }

    internal static string DecodePayload(string storedValue)
    {
        if (!storedValue.StartsWith(EnvelopePrefix, StringComparison.Ordinal))
        {
            return storedValue;
        }

        var body = storedValue[EnvelopePrefix.Length..];
        var padded = body.Replace('-', '+').Replace('_', '/');
        var mod = padded.Length % 4;
        if (mod == 2)
        {
            padded += "==";
        }
        else if (mod == 3)
        {
            padded += "=";
        }
        else if (mod == 1)
        {
            return storedValue;
        }

        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(padded));
        }
        catch (FormatException)
        {
            return storedValue;
        }
    }

    internal static IReadOnlyList<string> ParseDumpKeychainAccounts(string dumpOutput, string serviceName)
    {
        var accounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var isGenericPassword = false;
        string? currentService = null;
        string? currentAccount = null;

        void FlushRecord()
        {
            if (isGenericPassword &&
                !string.IsNullOrEmpty(currentAccount) &&
                string.Equals(currentService, serviceName, StringComparison.OrdinalIgnoreCase))
            {
                accounts.Add(currentAccount);
            }

            isGenericPassword = false;
            currentService = null;
            currentAccount = null;
        }

        foreach (var rawLine in dumpOutput.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("keychain:", StringComparison.Ordinal) ||
                line.StartsWith("class:", StringComparison.Ordinal))
            {
                if (line.StartsWith("keychain:", StringComparison.Ordinal))
                {
                    FlushRecord();
                    continue;
                }

                // New class inside or starting a record
                if (isGenericPassword || currentService is not null || currentAccount is not null)
                {
                    FlushRecord();
                }

                isGenericPassword = line.Contains("\"genp\"", StringComparison.Ordinal);
                continue;
            }

            if (!isGenericPassword)
            {
                continue;
            }

            if (line.StartsWith("\"svce\"<blob>=", StringComparison.Ordinal))
            {
                currentService = ParseBlobValue(line["\"svce\"<blob>=".Length..]);
            }
            else if (line.StartsWith("\"acct\"<blob>=", StringComparison.Ordinal))
            {
                currentAccount = ParseBlobValue(line["\"acct\"<blob>=".Length..]);
            }
        }

        FlushRecord();

        return accounts
            .OrderBy(static a => a, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static a => a, StringComparer.Ordinal)
            .ToArray();
    }

    private bool ProbeAvailability()
    {
        if (!_isMacOs || !_runner.ExecutableExists(SecurityExecutablePath))
        {
            return false;
        }

        try
        {
            var result = _runner.Run(SecurityExecutablePath, ["default-keychain", "-d", "user"]);
            return result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.StandardOutput);
        }
        catch
        {
            return false;
        }
    }

    private static void ValidateInteractiveToken(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        if (value.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            throw new ArgumentException($"Keychain identifier '{paramName}' must not contain control characters.", paramName);
        }
    }

    private static string EscapeInteractiveArg(string value)
    {
        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
    }

    [GeneratedRegex("^0x([0-9A-Fa-f]+)", RegexOptions.CultureInvariant)]
    private static partial Regex HexBlobRegex();

    private static string? ParseBlobValue(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            return trimmed[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);
        }

        var hexMatch = HexBlobRegex().Match(trimmed);
        if (hexMatch.Success && hexMatch.Groups[1].Value.Length % 2 == 0)
        {
            try
            {
                return Encoding.UTF8.GetString(Convert.FromHexString(hexMatch.Groups[1].Value));
            }
            catch (FormatException)
            {
                return null;
            }
        }

        return null;
    }
}
