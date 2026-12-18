namespace Dotrack.Abstractions.Security;

/// <summary>
/// Provides cross-platform, scope-isolated secret persistence for Dotrack plugins and hosts
/// without exposing host NuGet source credentials or persisting secrets in plaintext <c>config.json</c>.
/// </summary>
public interface ISecretStore
{
    /// <summary>
    /// Persists or updates <paramref name="value"/> under the isolated <paramref name="scope"/> and <paramref name="key"/>.
    /// </summary>
    /// <param name="scope">The logical secret namespace (for example, a plugin identifier such as <c>"dotrack.mirror"</c>).</param>
    /// <param name="key">The secret key within <paramref name="scope"/>.</param>
    /// <param name="value">The secret value to protect and store.</param>
    /// <param name="options">Optional persistence options controlling headless fallback behavior.</param>
    void SetSecret(string scope, string key, string value, SecretStoreOptions? options = null);

    /// <summary>
    /// Attempts to retrieve the secret stored under <paramref name="scope"/> and <paramref name="key"/>.
    /// </summary>
    /// <param name="scope">The logical secret namespace.</param>
    /// <param name="key">The secret key within <paramref name="scope"/>.</param>
    /// <returns>The stored secret value, or <see langword="null"/> if not found.</returns>
    string? TryGetSecret(string scope, string key);

    /// <summary>
    /// Removes the secret stored under <paramref name="scope"/> and <paramref name="key"/> if present.
    /// </summary>
    /// <param name="scope">The logical secret namespace.</param>
    /// <param name="key">The secret key within <paramref name="scope"/>.</param>
    /// <returns><see langword="true"/> if an existing secret was removed; otherwise, <see langword="false"/>.</returns>
    bool DeleteSecret(string scope, string key);

    /// <summary>
    /// Lists all secret keys stored within <paramref name="scope"/> in deterministic ascending order.
    /// Secret values are never returned.
    /// </summary>
    /// <param name="scope">The logical secret namespace.</param>
    /// <returns>The sorted list of secret keys currently persisted in <paramref name="scope"/>.</returns>
    IReadOnlyList<string> ListKeys(string scope);
}
