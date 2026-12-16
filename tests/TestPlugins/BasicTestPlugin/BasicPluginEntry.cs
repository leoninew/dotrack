using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Abstractions.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace DotRack.TestPlugins.Basic;

[PluginMetadata("DotRack.TestPlugins.Basic", DisplayName = "Basic Test Plugin")]
public sealed class BasicPluginEntry : IDotRackPlugin
{
    public void Configure(IPluginBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var greetingPrefix = builder.Configuration["basic:prefix"] ?? "Hello";
        builder.Services.AddSingleton(new GreetingFormatter(greetingPrefix));
        builder.AddCommand<HelloCommand>();
        builder.AddCommand<HelloSubCommand>();
    }
}

public sealed class GreetingFormatter(string prefix)
{
    public string Format(string name) => $"{prefix}, {name}!";
}

[Command("hello", Aliases = ["hi"], Description = "Greet a user from BasicTestPlugin.")]
public sealed class HelloCommand(GreetingFormatter formatter) : CommandBase
{
    [Option("-n|--name", Description = "Name to greet.")]
    public string Name { get; set; } = "DotRack";

    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var message = formatter.Format(Name);

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new { Message = message, Plugin = "BasicTestPlugin" });
        }
        else
        {
            context.Output.WriteResultLine(message);
        }

        return Task.FromResult(ExitCodes.Success);
    }
}

[Command("sub", Description = "Nested subcommand under hello.")]
public sealed class HelloSubCommand : CommandBase<HelloCommand>
{
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Output.WriteResultLine("hello-sub");
        return Task.FromResult(ExitCodes.Success);
    }
}
