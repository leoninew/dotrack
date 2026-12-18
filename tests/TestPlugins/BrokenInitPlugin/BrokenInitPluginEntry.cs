using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Plugins;

namespace Dotrack.TestPlugins.BrokenInit;

[PluginMetadata("Dotrack.TestPlugins.BrokenInit", DisplayName = "Broken Init Plugin")]
public sealed class BrokenInitPluginEntry : IDotrackPlugin
{
    public void Configure(IPluginBuilder builder)
    {
        throw new InvalidOperationException("Simulated plugin initialization crash.");
    }
}

[Command("broken", Description = "Command owned by BrokenInitPlugin.")]
public sealed class BrokenCommand : CommandBase
{
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(ExitCodes.Success);
}
