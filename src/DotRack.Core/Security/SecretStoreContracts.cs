namespace DotRack.Core.Security;

/// <summary>
/// Injectable abstraction for OS-level secret keyring services (macOS Keychain / Linux Secret Service)
/// used by <see cref="CrossPlatformSecretStore"/>.
/// </summary>
public interface ISecretKeyring
{
    /// <summary>Gets a value indicating whether an interactive or desktop OS keyring is available.</summary>
    bool IsAvailable { get; }

    /// <summary>Persists a secret value under the given service and account name.</summary>
    void SetSecret(string serviceName, string accountName, string secretValue);

    /// <summary>Retrieves a secret value, or <see langword="null"/> if not found.</summary>
    string? TryGetSecret(string serviceName, string accountName);

    /// <summary>Removes a secret value if present.</summary>
    bool DeleteSecret(string serviceName, string accountName);

    /// <summary>Lists all account names stored under <paramref name="serviceName"/>.</summary>
    IReadOnlyList<string> ListAccounts(string serviceName);
}

/// <summary>
/// Default headless/unavailable keyring implementation prompting callers to prefer environment variables
/// or explicit <c>0600</c> clear-text fallback.
/// </summary>
public sealed class UnavailableSecretKeyring : ISecretKeyring
{
    /// <summary>Gets a shared singleton instance.</summary>
    public static UnavailableSecretKeyring Instance { get; } = new();

    private UnavailableSecretKeyring()
    {
    }

    /// <inheritdoc />
    public bool IsAvailable => false;

    /// <inheritdoc />
    public void SetSecret(string serviceName, string accountName, string secretValue)
        => throw new PlatformNotSupportedException("System keyring is unavailable in this environment.");

    /// <inheritdoc />
    public string? TryGetSecret(string serviceName, string accountName) => null;

    /// <inheritdoc />
    public bool DeleteSecret(string serviceName, string accountName) => false;

    /// <inheritdoc />
    public IReadOnlyList<string> ListAccounts(string serviceName) => [];
}

/// <summary>
/// Injectable abstraction for POSIX file permission enforcement (<c>0600</c>) and over-permissive checks,
/// enabling deterministic cross-platform testing on Windows as well as Linux/macOS.
/// </summary>
public interface ISecretFilePermissionProvider
{
    /// <summary>Gets a value indicating whether POSIX permission checks apply.</summary>
    bool SupportsPosixModes { get; }

    /// <summary>Restricts <paramref name="filePath"/> to owner read/write only (<c>0600</c>).</summary>
    void SetOwnerReadWriteOnly(string filePath);

    /// <summary>Checks whether <paramref name="filePath"/> grants group or other access beyond <c>0600</c>.</summary>
    bool HasOverlyPermissiveMode(string filePath, out string? modeDescription);
}

/// <summary>
/// Default OS implementation of <see cref="ISecretFilePermissionProvider"/> using .NET UnixFileMode APIs on non-Windows platforms.
/// </summary>
public sealed class OsSecretFilePermissionProvider : ISecretFilePermissionProvider
{
    /// <summary>Gets a shared singleton instance.</summary>
    public static OsSecretFilePermissionProvider Instance { get; } = new();

    private OsSecretFilePermissionProvider()
    {
    }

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
