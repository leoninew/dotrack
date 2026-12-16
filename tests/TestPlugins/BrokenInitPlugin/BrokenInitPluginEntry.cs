using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Plugins;

namespace DotRack.TestPlugins.BrokenInit;

[PluginMetadata("DotRack.TestPlugins.BrokenInit", DisplayName = "Broken Init Plugin")]
public sealed class BrokenInitPluginEntry : IDotRackPlugin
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
