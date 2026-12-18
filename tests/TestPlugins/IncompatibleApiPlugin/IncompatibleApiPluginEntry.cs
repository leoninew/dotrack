using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Plugins;

namespace Dotrack.TestPlugins.IncompatibleApi;

[PluginMetadata("Dotrack.TestPlugins.IncompatibleApi", DisplayName = "Incompatible API Plugin", HostApiVersion = "9.9")]
public sealed class IncompatibleApiPluginEntry : IDotrackPlugin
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
