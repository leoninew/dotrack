namespace DotRack.Abstractions.Security;

/// <summary>
/// Controls secret persistence behavior for <see cref="ISecretStore"/>.
/// </summary>
public sealed class SecretStoreOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether headless Unix environments without an OS keyring
    /// may fall back to storing the secret in an owner-only (<c>0600</c>) file under the host secrets directory.
    /// Defaults to <see langword="false"/> to prevent silent plaintext persistence.
    /// </summary>
    public bool AllowClearTextFallback { get; set; }
}
