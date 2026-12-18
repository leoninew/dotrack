using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dotrack.Abstractions.Host;

namespace Dotrack.Plugins.Sources;

/// <summary>
/// Cross-platform <see cref="ICredentialStore"/> supporting:
/// - Windows: DPAPI (<see cref="ProtectedData"/>, <see cref="DataProtectionScope.CurrentUser"/>) in <c>&lt;ConfigDir&gt;/credentials.json</c>;
/// - macOS / Linux: injectable <see cref="ISystemKeyring"/>; headless fallback refuses cleartext unless
///   <c>--store-password-in-clear-text</c> is explicitly confirmed, enforcing POSIX <c>0600</c> and warning on <c>stderr</c> if permissions are overly broad.
/// </summary>
public sealed class CrossPlatformCredentialStore : ICredentialStore
{
    /// <summary>Canonical credentials store filename inside <c>&lt;ConfigDir&gt;</c>.</summary>
    public const string FileName = "credentials.json";

    private const string KeyringServiceName = "Dotrack.NuGetSources";
    private const string DpapiProtection = "dpapi";
    private const string ClearTextProtection = "cleartext";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private readonly ISystemKeyring _keyring;
    private readonly IFilePermissionProvider _permissions;
    private readonly bool _useWindowsDpapi;

    /// <summary>
    /// Initializes a new instance of the <see cref="CrossPlatformCredentialStore"/> class.
    /// </summary>
    public CrossPlatformCredentialStore(
        ISystemKeyring? keyring = null,
        IFilePermissionProvider? permissions = null,
        bool? simulateWindows = null)
    {
        _keyring = keyring ?? UnavailableSystemKeyring.Instance;
        _permissions = permissions ?? OsFilePermissionProvider.Instance;
        _useWindowsDpapi = simulateWindows ?? OperatingSystem.IsWindows();
    }

    /// <summary>Gets the full path to <c>&lt;ConfigDir&gt;/credentials.json</c>.</summary>
    public static string GetFilePath(IHostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Path.Combine(paths.ConfigDirectory, FileName);
    }

    /// <inheritdoc />
    public void Save(
        IHostPaths paths,
        string sourceName,
        StoredCredential credential,
        bool allowClearTextFallback,
        TextWriter standardError)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(standardError);

        var key = sourceName.Trim();

        // 1. Windows DPAPI
        if (_useWindowsDpapi)
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("Windows DPAPI protection is only supported on Windows.");
            }

            var protectedBytes = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(credential.Secret),
                optionalEntropy: null,
                scope: DataProtectionScope.CurrentUser);

            var doc = LoadFileOrEmpty(paths);
            doc.Entries[key] = new CredentialFileEntry
            {
                Username = credential.Username,
                AuthType = credential.AuthType,
                ApiKeyHeaderName = credential.ApiKeyHeaderName,
                Protection = DpapiProtection,
                SecretPayload = Convert.ToBase64String(protectedBytes),
            };
            SaveFileAtomic(paths, doc, enforcePosix0600: false);
            return;
        }

        // 2. macOS / Linux System Keyring when available
        if (_keyring.IsAvailable)
        {
            var payload = JsonSerializer.Serialize(credential, JsonOptions);
            _keyring.SetSecret(KeyringServiceName, key, payload);
            return;
        }

        // 3. Headless / SSH / Container fallback: refuse silent plaintext unless explicitly confirmed
        if (!allowClearTextFallback)
        {
            var envVarSuggestion = $"DOTRACK_SOURCE_{PluginSourceStore.NormalizeNameForEnv(key)}_PASSWORD";
            throw new SourceOperationException(
                $"System keyring is unavailable in this environment for source '{key}'. " +
                $"Prefer environment-based credentials (for example, '--secret-ref env:CORP_NUGET_PAT' or '{envVarSuggestion}'), " +
                $"or pass '--store-password-in-clear-text' to store in '{GetFilePath(paths)}' with POSIX 0600 permissions.");
        }

        var clearDoc = LoadFileOrEmpty(paths);
        clearDoc.Entries[key] = new CredentialFileEntry
        {
            Username = credential.Username,
            AuthType = credential.AuthType,
            ApiKeyHeaderName = credential.ApiKeyHeaderName,
            Protection = ClearTextProtection,
            SecretPayload = credential.Secret,
        };
        SaveFileAtomic(paths, clearDoc, enforcePosix0600: true);
    }

    /// <inheritdoc />
    public StoredCredential? TryLoad(IHostPaths paths, string sourceName, TextWriter standardError)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentNullException.ThrowIfNull(standardError);

        var key = sourceName.Trim();

        // Check system keyring first on non-Windows when available
        if (!_useWindowsDpapi && _keyring.IsAvailable)
        {
            var serialized = _keyring.TryGetSecret(KeyringServiceName, key);
            if (!string.IsNullOrWhiteSpace(serialized))
            {
                return JsonSerializer.Deserialize<StoredCredential>(serialized, JsonOptions);
            }
        }

        var filePath = GetFilePath(paths);
        if (!File.Exists(filePath))
        {
            return null;
        }

        // Warn on stderr when credentials.json has overly permissive POSIX mode
        if (_permissions.SupportsPosixModes &&
            _permissions.HasOverlyPermissiveMode(filePath, out var modeDesc))
        {
            standardError.WriteLine(
                $"Warning: credentials file '{filePath}' has overly permissive permissions ({modeDesc ?? "broad"}). Run 'chmod 600 \"{filePath}\"' to restrict access.");
        }

        var doc = LoadFileOrEmpty(paths);
        if (!TryGetEntryIgnoreCase(doc.Entries, key, out var entry) || entry is null)
        {
            return null;
        }

        string secret;
        if (string.Equals(entry.Protection, DpapiProtection, StringComparison.OrdinalIgnoreCase))
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new SourceOperationException(
                    $"Credential for source '{key}' is protected with Windows DPAPI and cannot be decrypted on this platform.");
            }

            try
            {
                var rawCipher = Convert.FromBase64String(entry.SecretPayload);
                var unprotected = ProtectedData.Unprotect(
                    rawCipher,
                    optionalEntropy: null,
                    scope: DataProtectionScope.CurrentUser);
                secret = Encoding.UTF8.GetString(unprotected);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                throw new SourceOperationException(
                    $"Failed to decrypt DPAPI credential for source '{key}'. Re-add the source credential or switch to 'env:' reference.",
                    ex);
            }
        }
        else if (string.Equals(entry.Protection, ClearTextProtection, StringComparison.OrdinalIgnoreCase))
        {
            secret = entry.SecretPayload;
        }
        else
        {
            throw new SourceOperationException(
                $"Credential for source '{key}' uses unsupported protection mode '{entry.Protection}'.");
        }

        return new StoredCredential(entry.Username, secret, entry.AuthType, entry.ApiKeyHeaderName);
    }

    /// <inheritdoc />
    public bool Remove(IHostPaths paths, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);

        var key = sourceName.Trim();
        var removed = false;

        if (!_useWindowsDpapi && _keyring.IsAvailable)
        {
            removed |= _keyring.DeleteSecret(KeyringServiceName, key);
        }

        var filePath = GetFilePath(paths);
        if (File.Exists(filePath))
        {
            var doc = LoadFileOrEmpty(paths);
            var matchedKey = doc.Entries.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            if (matchedKey is not null && doc.Entries.Remove(matchedKey))
            {
                SaveFileAtomic(paths, doc, enforcePosix0600: !_useWindowsDpapi);
                removed = true;
            }
        }

        return removed;
    }

    private static CredentialFileDocument LoadFileOrEmpty(IHostPaths paths)
    {
        var path = GetFilePath(paths);
        if (!File.Exists(path))
        {
            return new CredentialFileDocument();
        }

        var json = File.ReadAllText(path, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new CredentialFileDocument();
        }

        try
        {
            var doc = JsonSerializer.Deserialize<CredentialFileDocument>(json, JsonOptions)
                ?? new CredentialFileDocument();
            doc.Entries = new Dictionary<string, CredentialFileEntry>(
                doc.Entries ?? [],
                StringComparer.OrdinalIgnoreCase);
            return doc;
        }
        catch (JsonException ex)
        {
            throw new SourceOperationException($"Credentials store file '{path}' contains malformed JSON: {ex.Message}", ex);
        }
    }

    private void SaveFileAtomic(IHostPaths paths, CredentialFileDocument document, bool enforcePosix0600)
    {
        var targetPath = GetFilePath(paths);
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = Path.Combine(
            string.IsNullOrEmpty(directory) ? "." : directory,
            $".{FileName}.{Guid.NewGuid():N}.tmp");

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
                    // Best-effort cleanup.
                }
            }
        }
    }

    private static bool TryGetEntryIgnoreCase(
        Dictionary<string, CredentialFileEntry> entries,
        string key,
        out CredentialFileEntry? entry)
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
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }

    private sealed class CredentialFileDocument
    {
        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; } = 1;

        [JsonPropertyName("entries")]
        public Dictionary<string, CredentialFileEntry> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class CredentialFileEntry
    {
        [JsonPropertyName("username")]
        public string? Username { get; set; }

        [JsonPropertyName("authType")]
        public PluginSourceAuthType AuthType { get; set; } = PluginSourceAuthType.Basic;

        [JsonPropertyName("apiKeyHeaderName")]
        public string? ApiKeyHeaderName { get; set; }

        [JsonPropertyName("protection")]
        public string Protection { get; set; } = string.Empty;

        [JsonPropertyName("secretPayload")]
        public string SecretPayload { get; set; } = string.Empty;
    }
}
