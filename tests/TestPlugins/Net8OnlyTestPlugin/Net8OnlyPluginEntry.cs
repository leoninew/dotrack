using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Plugins;

namespace DotRack.TestPlugins.Net8Only;

public sealed class Net8OnlyPluginEntry : IDotRackPlugin
{
    public void Configure(IPluginBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddCommand<Net8OnlyCommand>();
    }
}

[Command("net8-only", Description = "Command provided by a net8.0-only plugin.")]
public sealed class Net8OnlyCommand : CommandBase
{
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Output.WriteResultLine("net8-only-ok");
        return Task.FromResult(ExitCodes.Success);
    }
}
