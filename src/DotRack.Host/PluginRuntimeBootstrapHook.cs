using DotRack.Core.Hosting;
using DotRack.Plugins;

namespace DotRack.Host;

/// <summary>
/// Bridges <see cref="DotRackHostBuilder"/>'s <see cref="IPluginBootstrapHook"/> to <see cref="IPluginRuntime"/>,
/// preserving the clean dependency direction (<c>DotRack.Host</c> -> <c>DotRack.Core</c> + <c>DotRack.Plugins</c>).
/// </summary>
internal sealed class PluginRuntimeBootstrapHook(
    IPluginRuntime pluginRuntime,
    PluginHostOptions pluginOptions) : IPluginBootstrapHook
{
    public void Configure(PluginBootstrapContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!pluginOptions.Enabled)
        {
            return;
        }

        var initContext = new PluginInitializationContext(
            context.Host,
            context.Paths,
            context.Configuration,
            context.Services,
            pluginOptions,
            context.StandardError,
            context.Stage0.FirstCommandToken,
            entry => context.Commands.AddPlaceholderCommand(
                entry.Name,
                entry.Description,
                entry.Aliases,
                entry.PluginId));

        pluginRuntime.Initialize(initContext);
    }
}
