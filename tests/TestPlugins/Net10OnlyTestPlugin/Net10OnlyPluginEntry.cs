using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Plugins;

namespace Dotrack.TestPlugins.Net10Only;

public sealed class Net10OnlyPluginEntry : IDotrackPlugin
{
    public void Configure(IPluginBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddCommand<Net10OnlyCommand>();
    }
}

[Command("net10-only", Description = "Command provided by a net10.0-only plugin.")]
public sealed class Net10OnlyCommand : CommandBase
{
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Output.WriteResultLine("net10-only-ok");
        return Task.FromResult(ExitCodes.Success);
    }
}
