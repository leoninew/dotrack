using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dotrack.Abstractions.Host;
using Dotrack.Abstractions.Security;
using Dotrack.Core.Configuration;

namespace Dotrack.Core.Security;

/// <summary>
/// Scope-isolated cross-platform <see cref="ISecretStore"/> persisting plugin secrets under
/// <c>&lt;ConfigDir&gt;/secrets/&lt;scope&gt;.json</c> (physically separate from host NuGet <c>credentials.json</c>
/// and plaintext <c>config.json</c>).
/// </summary>
public sealed class CrossPlatformSecretStore : ISecretStore
{
    /// <summary>Subdirectory name inside <see cref="IHostPaths.ConfigDirectory"/> holding scoped secret stores.</summary>
    public const string SecretsDirectoryName = "secrets";

    private const string KeyringServicePrefix = "Dotrack.Secrets.";
    private const string DpapiProtection = "dpapi";
    private const string ClearTextProtection = "cleartext";
    private const int MaxScopeLength = 128;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private readonly IHostPaths _paths;
    private readonly TextWriter _standardError;
    private readonly ISecretKeyring _keyring;
    private readonly ISecretFilePermissionProvider _permissions;
    private readonly bool _useWindowsDpapi;
    private readonly string _configDirectoryHash;
    private readonly bool _allowLegacyKeyringFallback;

    /// <summary>
    /// Initializes a new instance of the <see cref="CrossPlatformSecretStore"/> class.
    /// </summary>
    public CrossPlatformSecretStore(
        IHostPaths paths,
        TextWriter standardError,
        ISecretKeyring? keyring = null,
        ISecretFilePermissionProvider? permissions = null,
        bool? simulateWindows = null)
        : this(paths, standardError, keyring, permissions, simulateWindows, getEnvironmentVariable: null, defaultConfigDirectoryOverride: null)
    {
    }

    internal CrossPlatformSecretStore(
        IHostPaths paths,
        TextWriter standardError,
        ISecretKeyring? keyring,
        ISecretFilePermissionProvider? permissions,
        bool? simulateWindows,
        Func<string, string?>? getEnvironmentVariable,
        string? defaultConfigDirectoryOverride)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(standardError);

        _paths = paths;
        _standardError = standardError;
        _keyring = keyring ?? PlatformSecretKeyring.CreateDefault();
        _permissions = permissions ?? OsSecretFilePermissionProvider.Instance;
        _useWindowsDpapi = simulateWindows ?? OperatingSystem.IsWindows();

        var canonicalConfigDir = CanonicalizeDirectoryPath(paths.ConfigDirectory);
        _configDirectoryHash = ComputeConfigDirectoryHash(canonicalConfigDir);
        _allowLegacyKeyringFallback = ShouldAllowLegacyKeyringFallback(
            canonicalConfigDir,
            getEnvironmentVariable ?? Environment.GetEnvironmentVariable,
            defaultConfigDirectoryOverride);
    }

    /// <summary>
    /// Resolves the validated physical file path for <paramref name="scope"/> under <c>&lt;ConfigDir&gt;/secrets/</c>.
    /// </summary>
    public static string GetScopeFilePath(IHostPaths paths, string scope)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var normalizedScope = ValidateScope(scope);
        var secretsRoot = Path.GetFullPath(Path.Combine(paths.ConfigDirectory, SecretsDirectoryName));
        var candidate = Path.GetFullPath(Path.Combine(secretsRoot, $"{normalizedScope}.json"));
        var rootPrefix = secretsRoot.EndsWith(Path.DirectorySeparatorChar)
            ? secretsRoot
            : secretsRoot + Path.DirectorySeparatorChar;

        if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Secret scope '{scope}' resolves outside the host secrets directory.", nameof(scope));
        }

        return candidate;
    }

    /// <summary>
    /// Validates and normalizes a secret scope identifier, rejecting traversal or separator characters.
    /// </summary>
    public static string ValidateScope(string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);

        var trimmed = scope.Trim();
        if (trimmed.Length > MaxScopeLength)
        {
            throw new ArgumentException(
                $"Secret scope '{trimmed}' exceeds maximum length of {MaxScopeLength} characters.",
                nameof(scope));
        }

        if (trimmed.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Secret scope '{trimmed}' must not contain '..' path traversal sequences.",
                nameof(scope));
        }

        if (!char.IsAsciiLetterOrDigit(trimmed[0]))
        {
            throw new ArgumentException(
                $"Secret scope '{trimmed}' must start with an ASCII letter or digit.",
                nameof(scope));
        }

        foreach (var ch in trimmed)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-'))
            {
                throw new ArgumentException(
                    $"Secret scope '{trimmed}' contains invalid character '{ch}'. Allowed characters are ASCII letters, digits, '.', '_', and '-'.",
                    nameof(scope));
            }
        }

        return trimmed.ToLowerInvariant();
    }

    /// <inheritdoc />
    public void SetSecret(string scope, string key, string value, SecretStoreOptions? options = null)
    {
        var normalizedScope = ValidateScope(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        var normalizedKey = key.Trim();

        // 1. Windows DPAPI
        if (_useWindowsDpapi)
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("Windows DPAPI secret protection is only supported on Windows.");
            }

            var protectedBytes = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(value),
                optionalEntropy: null,
                scope: DataProtectionScope.CurrentUser);

            var doc = LoadFileOrEmpty(normalizedScope);
            doc.Entries[normalizedKey] = new SecretFileEntry
            {
                Protection = DpapiProtection,
                SecretPayload = Convert.ToBase64String(protectedBytes),
            };
            SaveFileAtomic(normalizedScope, doc, enforcePosix0600: false);
            return;
        }

        // 2. macOS / Linux System Keyring when available
        if (_keyring.IsAvailable)
        {
            try
            {
                _keyring.SetSecret(GetKeyringServiceName(normalizedScope), normalizedKey, value);
                return;
            }
            catch (SecretStoreException ex) when (options?.AllowClearTextFallback == true)
            {
                _standardError.WriteLine(
                    $"Warning: system keyring write failed for scope '{normalizedScope}' ({ex.Message}); falling back to owner-only (0600) secret file.");
                _standardError.Flush();
            }
        }

        // 3. Headless Unix fallback: refuse silent plaintext unless explicitly allowed
        if (options?.AllowClearTextFallback != true)
        {
            var filePath = GetScopeFilePath(_paths, normalizedScope);
            throw new SecretStoreException(
                $"System keyring is unavailable in this environment for secret scope '{normalizedScope}'. " +
                $"Prefer passing secrets via environment variables, or opt into owner-only (0600) storage at '{filePath}' via AllowClearTextFallback.");
        }

        var clearDoc = LoadFileOrEmpty(normalizedScope);
        clearDoc.Entries[normalizedKey] = new SecretFileEntry
        {
            Protection = ClearTextProtection,
            SecretPayload = value,
        };
        SaveFileAtomic(normalizedScope, clearDoc, enforcePosix0600: true);
    }

    /// <inheritdoc />
    public string? TryGetSecret(string scope, string key)
    {
        var normalizedScope = ValidateScope(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var normalizedKey = key.Trim();

        if (!_useWindowsDpapi && _keyring.IsAvailable)
        {
            try
            {
                var fromKeyring = _keyring.TryGetSecret(GetKeyringServiceName(normalizedScope), normalizedKey);
                if (fromKeyring is not null)
                {
                    return fromKeyring;
                }

                if (_allowLegacyKeyringFallback)
                {
                    var fromLegacy = _keyring.TryGetSecret(GetLegacyKeyringServiceName(normalizedScope), normalizedKey);
                    if (fromLegacy is not null)
                    {
                        return fromLegacy;
                    }
                }
            }
            catch (SecretStoreException)
            {
                // Fall through to check if a local 0600 fallback secret exists before surfacing failure.
                if (!File.Exists(GetScopeFilePath(_paths, normalizedScope)))
                {
                    throw;
                }
            }
        }

        var filePath = GetScopeFilePath(_paths, normalizedScope);
        if (!File.Exists(filePath))
        {
            return null;
        }

        WarnIfOverlyPermissive(filePath);

        var doc = LoadFileOrEmpty(normalizedScope);
        if (!TryGetEntryIgnoreCase(doc.Entries, normalizedKey, out var entry) || entry is null)
        {
            return null;
        }

        if (string.Equals(entry.Protection, DpapiProtection, StringComparison.OrdinalIgnoreCase))
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new SecretStoreException(
                    $"Secret '{normalizedKey}' in scope '{normalizedScope}' is protected with Windows DPAPI and cannot be decrypted on this platform.");
            }

            try
            {
                var rawCipher = Convert.FromBase64String(entry.SecretPayload);
                var unprotected = ProtectedData.Unprotect(
                    rawCipher,
                    optionalEntropy: null,
                    scope: DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(unprotected);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                throw new SecretStoreException(
                    $"Failed to decrypt DPAPI secret '{normalizedKey}' in scope '{normalizedScope}'. Re-store the secret or use environment variables.",
                    ex);
            }
        }

        if (string.Equals(entry.Protection, ClearTextProtection, StringComparison.OrdinalIgnoreCase))
        {
            return entry.SecretPayload;
        }

        throw new SecretStoreException(
            $"Secret '{normalizedKey}' in scope '{normalizedScope}' uses unsupported protection mode '{entry.Protection}'.");
    }

    /// <inheritdoc />
    public bool DeleteSecret(string scope, string key)
    {
        var normalizedScope = ValidateScope(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var normalizedKey = key.Trim();
        var removed = false;

        if (!_useWindowsDpapi && _keyring.IsAvailable)
        {
            removed |= _keyring.DeleteSecret(GetKeyringServiceName(normalizedScope), normalizedKey);
            if (_allowLegacyKeyringFallback)
            {
                removed |= _keyring.DeleteSecret(GetLegacyKeyringServiceName(normalizedScope), normalizedKey);
            }
        }

        var filePath = GetScopeFilePath(_paths, normalizedScope);
        if (File.Exists(filePath))
        {
            var doc = LoadFileOrEmpty(normalizedScope);
            var matchedKey = doc.Entries.Keys.FirstOrDefault(k => string.Equals(k, normalizedKey, StringComparison.OrdinalIgnoreCase));
            if (matchedKey is not null && doc.Entries.Remove(matchedKey))
            {
                SaveFileAtomic(normalizedScope, doc, enforcePosix0600: !_useWindowsDpapi);
                removed = true;
            }
        }

        return removed;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ListKeys(string scope)
    {
        var normalizedScope = ValidateScope(scope);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!_useWindowsDpapi && _keyring.IsAvailable)
        {
            foreach (var account in _keyring.ListAccounts(GetKeyringServiceName(normalizedScope)))
            {
                if (!string.IsNullOrWhiteSpace(account))
                {
                    keys.Add(account.Trim());
                }
            }

            if (_allowLegacyKeyringFallback)
            {
                foreach (var account in _keyring.ListAccounts(GetLegacyKeyringServiceName(normalizedScope)))
                {
                    if (!string.IsNullOrWhiteSpace(account))
                    {
                        keys.Add(account.Trim());
                    }
                }
            }
        }

        var filePath = GetScopeFilePath(_paths, normalizedScope);
        if (File.Exists(filePath))
        {
            WarnIfOverlyPermissive(filePath);
            var doc = LoadFileOrEmpty(normalizedScope);
            foreach (var key in doc.Entries.Keys)
            {
                keys.Add(key);
            }
        }

        return keys
            .OrderBy(static k => k, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static k => k, StringComparer.Ordinal)
            .ToArray();
    }

    internal string GetKeyringServiceName(string normalizedScope)
        => $"{KeyringServicePrefix}{_configDirectoryHash}.{normalizedScope}";

    private static string GetLegacyKeyringServiceName(string normalizedScope)
        => $"{KeyringServicePrefix}{normalizedScope}";

    private static string ComputeConfigDirectoryHash(string canonicalConfigDirectory)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalConfigDirectory));
        return Convert.ToHexString(digest)[..16].ToLowerInvariant();
    }

    private static string CanonicalizeDirectoryPath(string directoryPath)
    {
        var fullPath = Path.GetFullPath(directoryPath);
        var resolved = ResolvePathSymlinks(fullPath);
        var trimmed = Path.TrimEndingDirectorySeparator(resolved);
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            return trimmed.ToLowerInvariant();
        }

        return trimmed;
    }

    private static string ResolvePathSymlinks(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root))
        {
            return fullPath;
        }

        var relative = fullPath[root.Length..];
        var current = root;
        foreach (var segment in relative.Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            try
            {
                if (Directory.Exists(current))
                {
                    var target = new DirectoryInfo(current).ResolveLinkTarget(returnFinalTarget: true);
                    if (target is not null)
                    {
                        current = target.FullName;
                    }
                }
                else if (File.Exists(current))
                {
                    var target = new FileInfo(current).ResolveLinkTarget(returnFinalTarget: true);
                    if (target is not null)
                    {
                        current = target.FullName;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep best-effort path when an ancestor cannot be inspected.
            }
        }

        return Path.GetFullPath(current);
    }

    private static bool ShouldAllowLegacyKeyringFallback(
        string canonicalConfigDirectory,
        Func<string, string?> getEnvironmentVariable,
        string? defaultConfigDirectoryOverride)
    {
        if (!string.IsNullOrWhiteSpace(getEnvironmentVariable("DOTRACK_HOME")))
        {
            return false;
        }

        var defaultConfigDir = defaultConfigDirectoryOverride
            ?? HostPathsResolver.Resolve(getEnvironmentVariable: getEnvironmentVariable).ConfigDirectory;
        var canonicalDefault = CanonicalizeDirectoryPath(defaultConfigDir);
        return string.Equals(canonicalConfigDirectory, canonicalDefault, StringComparison.Ordinal);
    }

    private void WarnIfOverlyPermissive(string filePath)
    {
        if (_permissions.SupportsPosixModes &&
            _permissions.HasOverlyPermissiveMode(filePath, out var modeDesc))
        {
            _standardError.WriteLine(
                $"Warning: secret store file '{filePath}' has overly permissive permissions ({modeDesc ?? "broad"}). Run 'chmod 600 \"{filePath}\"' to restrict access.");
            _standardError.Flush();
        }
    }

    private SecretFileDocument LoadFileOrEmpty(string normalizedScope)
    {
        var path = GetScopeFilePath(_paths, normalizedScope);
        if (!File.Exists(path))
        {
            return new SecretFileDocument();
        }

        var json = File.ReadAllText(path, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new SecretFileDocument();
        }

        try
        {
            var doc = JsonSerializer.Deserialize<SecretFileDocument>(json, JsonOptions)
                ?? new SecretFileDocument();
            doc.Entries = new Dictionary<string, SecretFileEntry>(
                doc.Entries ?? [],
                StringComparer.OrdinalIgnoreCase);
            return doc;
        }
        catch (JsonException ex)
        {
            throw new SecretStoreException($"Secret store file '{path}' contains malformed JSON: {ex.Message}", ex);
        }
    }

    private void SaveFileAtomic(string normalizedScope, SecretFileDocument document, bool enforcePosix0600)
    {
        var targetPath = GetScopeFilePath(_paths, normalizedScope);
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = Path.Combine(
            string.IsNullOrEmpty(directory) ? "." : directory,
            $".{normalizedScope}.{Guid.NewGuid():N}.tmp");

        try
        {
            var json = JsonSerializer.Serialize(document, JsonOptions) + "\n";
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Utf8NoBom))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            if (enforcePosix0600 && _permissions.SupportsPosixModes)
            {
                _permissions.SetOwnerReadWriteOnly(tempPath);
            }

            File.Move(tempPath, targetPath, overwrite: true);

            if (enforcePosix0600 && _permissions.SupportsPosixModes)
            {
                _permissions.SetOwnerReadWriteOnly(targetPath);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort temp file cleanup.
                }
            }
        }
    }

    private static bool TryGetEntryIgnoreCase(
        Dictionary<string, SecretFileEntry> entries,
        string key,
        out SecretFileEntry? entry)
    {
        foreach (var kvp in entries)
        {
            if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                entry = kvp.Value;
                return true;
            }
        }

        entry = null;
        return false;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        return new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
    }

    private sealed class SecretFileDocument
    {
        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; } = 1;

        [JsonPropertyName("entries")]
        public Dictionary<string, SecretFileEntry> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class SecretFileEntry
    {
        [JsonPropertyName("protection")]
        public string Protection { get; set; } = string.Empty;

        [JsonPropertyName("secretPayload")]
        public string SecretPayload { get; set; } = string.Empty;
    }
}
