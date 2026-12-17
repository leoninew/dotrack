using DotRack.Abstractions.Security;

namespace DotRack.Core.Security;

/// <summary>
/// Thread-safe in-memory <see cref="ISecretStore"/> implementation intended for deterministic unit testing
/// and ephemeral white-label hosts.
/// </summary>
public sealed class InMemorySecretStore : ISecretStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Dictionary<string, string>> _scopes = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public void SetSecret(string scope, string key, string value, SecretStoreOptions? options = null)
    {
        var normalizedScope = CrossPlatformSecretStore.ValidateScope(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        lock (_gate)
        {
            if (!_scopes.TryGetValue(normalizedScope, out var entries))
            {
                entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _scopes[normalizedScope] = entries;
            }

            entries[key.Trim()] = value;
        }
    }

    /// <inheritdoc />
    public string? TryGetSecret(string scope, string key)
    {
        var normalizedScope = CrossPlatformSecretStore.ValidateScope(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        lock (_gate)
        {
            if (_scopes.TryGetValue(normalizedScope, out var entries) &&
                entries.TryGetValue(key.Trim(), out var value))
            {
                return value;
            }

            return null;
        }
    }

    /// <inheritdoc />
    public bool DeleteSecret(string scope, string key)
    {
        var normalizedScope = CrossPlatformSecretStore.ValidateScope(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        lock (_gate)
        {
            return _scopes.TryGetValue(normalizedScope, out var entries) &&
                   entries.Remove(key.Trim());
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ListKeys(string scope)
    {
        var normalizedScope = CrossPlatformSecretStore.ValidateScope(scope);

        lock (_gate)
        {
            if (!_scopes.TryGetValue(normalizedScope, out var entries))
            {
                return [];
            }

            return entries.Keys
                .OrderBy(static k => k, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static k => k, StringComparer.Ordinal)
                .ToArray();
        }
    }
}
