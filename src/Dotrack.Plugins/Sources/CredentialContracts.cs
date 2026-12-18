using Dotrack.Abstractions.Host;

namespace Dotrack.Plugins.Sources;

/// <summary>
/// Credential payload stored in or retrieved from <see cref="ICredentialStore"/>.
/// Redacts <see cref="Secret"/> in <see cref="ToString"/>.
/// </summary>
public sealed record StoredCredential(
    string? Username,
    string Secret,
    PluginSourceAuthType AuthType,
    string? ApiKeyHeaderName = null)
{
    /// <inheritdoc />
    public override string ToString()
        => $"StoredCredential(AuthType={AuthType}, Username={Username ?? "<none>"}, Secret=[REDACTED])";
}

/// <summary>
/// Effective resolved credential ready for HTTP / NuGet authentication.
/// Redacts <see cref="Secret"/> in <see cref="ToString"/>.
/// </summary>
public sealed record ResolvedSourceCredential(
    string? Username,
    string Secret,
    PluginSourceAuthType AuthType,
    string? ApiKeyHeaderName,
    string Provenance)
{
    /// <inheritdoc />
    public override string ToString()
        => $"ResolvedSourceCredential(AuthType={AuthType}, Username={Username ?? "<none>"}, Provenance={Provenance}, Secret=[REDACTED])";
}

/// <summary>
/// Injectable abstraction for OS-level secret keyring services (macOS Keychain / Linux Secret Service).
/// </summary>
public interface ISystemKeyring
{
    /// <summary>Gets a value indicating whether an interactive or desktop OS keyring is available.</summary>
    bool IsAvailable { get; }

    /// <summary>Persists a secret payload under the given service and account name.</summary>
    void SetSecret(string serviceName, string accountName, string secretPayload);

    /// <summary>Retrieves a secret payload, or <see langword="null"/> if not found.</summary>
    string? TryGetSecret(string serviceName, string accountName);

    /// <summary>Removes a secret payload if present.</summary>
    bool DeleteSecret(string serviceName, string accountName);
}

/// <summary>
/// Default headless/unavailable keyring implementation prompting callers to prefer <c>env:</c> references.
/// </summary>
public sealed class UnavailableSystemKeyring : ISystemKeyring
{
    /// <summary>Gets a shared singleton instance.</summary>
    public static UnavailableSystemKeyring Instance { get; } = new();

    /// <inheritdoc />
    public bool IsAvailable => false;

    /// <inheritdoc />
    public void SetSecret(string serviceName, string accountName, string secretPayload)
        => throw new PlatformNotSupportedException("System keyring is unavailable in this environment.");

    /// <inheritdoc />
    public string? TryGetSecret(string serviceName, string accountName) => null;

    /// <inheritdoc />
    public bool DeleteSecret(string serviceName, string accountName) => false;
}

/// <summary>
/// Injectable abstraction for POSIX file permission enforcement (<c>0600</c>) and over-permissive checks,
/// allowing deterministic cross-platform testing on Windows as well as Linux/macOS.
/// </summary>
public interface IFilePermissionProvider
{
    /// <summary>Gets a value indicating whether POSIX permission checks apply.</summary>
    bool SupportsPosixModes { get; }

    /// <summary>Restricts <paramref name="filePath"/> to owner read/write only (<c>0600</c>).</summary>
    void SetOwnerReadWriteOnly(string filePath);

    /// <summary>Checks whether <paramref name="filePath"/> grants group or other access beyond <c>0600</c>.</summary>
    bool HasOverlyPermissiveMode(string filePath, out string? modeDescription);
}

/// <summary>
/// Default OS implementation of <see cref="IFilePermissionProvider"/> using .NET UnixFileMode APIs on non-Windows platforms.
/// </summary>
public sealed class OsFilePermissionProvider : IFilePermissionProvider
{
    /// <summary>Gets a shared singleton instance.</summary>
    public static OsFilePermissionProvider Instance { get; } = new();

    /// <inheritdoc />
    public bool SupportsPosixModes => !OperatingSystem.IsWindows();

    /// <inheritdoc />
    public void SetOwnerReadWriteOnly(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    /// <inheritdoc />
    public bool HasOverlyPermissiveMode(string filePath, out string? modeDescription)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!OperatingSystem.IsWindows() && File.Exists(filePath))
        {
            var mode = File.GetUnixFileMode(filePath);
            var unsafeBits = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                             UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((mode & unsafeBits) != 0)
            {
                modeDescription = Convert.ToString((int)mode, 8).PadLeft(4, '0');
                return true;
            }
        }

        modeDescription = null;
        return false;
    }
}

/// <summary>
/// Persistent machine-local credential store abstraction backing Level 4 of the 5-level credential chain.
/// </summary>
public interface ICredentialStore
{
    /// <summary>Saves a credential for <paramref name="sourceName"/>.</summary>
    void Save(
        IHostPaths paths,
        string sourceName,
        StoredCredential credential,
        bool allowClearTextFallback,
        TextWriter standardError);

    /// <summary>Attempts to load a stored credential for <paramref name="sourceName"/>.</summary>
    StoredCredential? TryLoad(IHostPaths paths, string sourceName, TextWriter standardError);

    /// <summary>Removes any stored credential for <paramref name="sourceName"/>.</summary>
    bool Remove(IHostPaths paths, string sourceName);
}
