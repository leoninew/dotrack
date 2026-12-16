using DotRack.Abstractions.Commands;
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

        var pluginBuilder = new CorePluginBuilder(
            context.Configuration,
            context.Services,
            context.Host,
            context.Paths,
            context.Commands,
            deferCommit: true);

        var initContext = new PluginInitializationContext(
            context.Host,
            context.Paths,
            context.Configuration,
            context.Services,
            pluginOptions,
            context.StandardError,
            context.Stage0.FirstCommandToken,
            registerPlaceholderCommand: entry => context.Commands.AddPlaceholderCommand(
                entry.Name,
                entry.Description,
                entry.Aliases,
                entry.PluginId),
            pluginBuilder: pluginBuilder,
            removePlaceholderCommand: name => context.Commands.RemovePlaceholderCommand(name),
            registerDegradedCommand: (entry, diagnosticMessage) =>
            {
                context.Commands.AddCommand(entry.Name, cmd =>
                {
                    cmd.WithDescription($"[degraded] {entry.Description ?? entry.PluginId}")
                        .WithAllowUnmatchedTokens()
                        .WithHandler((cmdCtx, _) =>
                        {
                            cmdCtx.Output.WriteError(diagnosticMessage);
                            return Task.FromResult(ExitCodes.RuntimeError);
                        });

                    if (entry.Aliases is { Count: > 0 })
                    {
                        cmd.WithAliases([.. entry.Aliases]);
                    }
                });
            },
            commitPluginRegistration: pluginBuilder.Commit);

        pluginRuntime.Initialize(initContext);
    }
}
