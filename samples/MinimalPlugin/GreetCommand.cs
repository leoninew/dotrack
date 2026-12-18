using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;

namespace Dotrack.Samples.MinimalPlugin;

/// <summary>
/// Sample declarative command demonstrating positional arguments, typed options, configuration lookup, and text|json output.
/// </summary>
[Command("greet", Aliases = ["gr"], Description = "Greet a target using Dotrack DI and configuration.")]
public sealed class GreetCommand(GreetingFormatter formatter) : CommandBase
{
    /// <summary>Gets or sets the target name.</summary>
    [Argument(0, "name", Description = "Name to greet (default: World).", Required = false)]
    public string Name { get; set; } = "World";

    /// <summary>Gets or sets the number of times to repeat the greeting (1..10).</summary>
    [Option("--times", Description = "Number of times to repeat the greeting (default: 1).")]
    public int Times { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether to format the greeting in uppercase.</summary>
    [Option("-u|--uppercase", Description = "Render the greeting in uppercase.")]
    public bool Uppercase { get; set; }

    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (Times < 1 || Times > 10)
        {
            throw new CommandUsageException(
                $"Option '--times' must be between 1 and 10 (received {Times}).",
                "greet",
                "--times");
        }

        var prefix = context.Configuration["greet:prefix"] ?? "Hello";
        var message = formatter.Format(prefix, Name, Uppercase);
        var lines = Enumerable.Repeat(message, Times).ToArray();

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                Host = context.Host.ApplicationName,
                Target = Name,
                Prefix = prefix,
                Times,
                Messages = lines,
            });
            return Task.FromResult(ExitCodes.Success);
        }

        foreach (var line in lines)
        {
            context.Output.WriteResultLine(line);
        }

        return Task.FromResult(ExitCodes.Success);
    }
}
