using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Plugins;

namespace DotRack.TestPlugins.IncompatibleApi;

[PluginMetadata("DotRack.TestPlugins.IncompatibleApi", DisplayName = "Incompatible API Plugin", HostApiVersion = "9.9")]
public sealed class IncompatibleApiPluginEntry : IDotRackPlugin
{
    public void Configure(IPluginBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddCommand<IncompatibleCommand>();
    }
}

[Command("incompat", Description = "Command from incompatible API plugin.")]
public sealed class IncompatibleCommand : CommandBase
{
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(ExitCodes.Success);
}
