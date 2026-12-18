using Dotrack.Abstractions.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Dotrack.Samples.MinimalPlugin;

/// <summary>
/// Minimal Dotrack plugin entry point demonstrating service and command registration
/// without prematurely building the DI container.
/// </summary>
[PluginMetadata(
    "Dotrack.Samples.MinimalPlugin",
    DisplayName = "Minimal Sample Plugin",
    Description = "Demonstrates declarative commands, DI/configuration injection, and text|json output.")]
public sealed class MinimalPluginEntry : IDotrackPlugin
{
    /// <inheritdoc />
    public void Configure(IPluginBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddSingleton<GreetingFormatter>();
        builder.AddCommand<GreetCommand>();
    }
}

/// <summary>
/// Sample DI service consumed by <see cref="GreetCommand"/>.
/// </summary>
public sealed class GreetingFormatter
{
    /// <summary>Formats a greeting message using optional uppercase transformation.</summary>
    public string Format(string prefix, string name, bool uppercase)
    {
        var text = $"{prefix}, {name}!";
        return uppercase ? text.ToUpperInvariant() : text;
    }
}
