namespace Dotrack.Abstractions.Plugins;

/// <summary>
/// Entry point implemented by every Dotrack plugin package.
/// A plugin assembly must expose exactly one public non-abstract implementation of this interface.
/// </summary>
public interface IDotrackPlugin
{
    /// <summary>
    /// Configures plugin services and commands using the host-supplied <paramref name="builder"/>.
    /// Plugins must use <see cref="IPluginBuilder.Configuration"/> directly and must never build an
    /// intermediate service provider during configuration.
    /// </summary>
    /// <param name="builder">The plugin registration builder.</param>
    void Configure(IPluginBuilder builder);
}
