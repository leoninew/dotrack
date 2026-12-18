namespace Dotrack.Core.Configuration;

/// <summary>
/// Represents a single effective configuration entry together with the layer that supplied it.
/// </summary>
/// <param name="Key">The normalized hierarchical configuration key (for example, <c>output:format</c>).</param>
/// <param name="Value">The effective configuration value.</param>
/// <param name="Source">The provenance label (for example, <c>Default</c>, <c>BaseConfig</c>, <c>Profile:prod</c>, <c>Environment:DOTRACK_OUTPUT</c>, or <c>CommandLine</c>).</param>
public sealed record ConfigEntry(string Key, string Value, string Source);
