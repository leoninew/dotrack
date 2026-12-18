using Microsoft.Extensions.DependencyInjection;

namespace Dotrack.Plugins;

/// <summary>
/// M1 no-op implementation of <see cref="IPluginRuntime"/> registering runtime abstractions without loading any plugins.
/// Replaced by the isolated <c>AssemblyLoadContext</c> plugin runtime in M2.
/// </summary>
public sealed class NullPluginRuntime : IPluginRuntime
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NullPluginRuntime"/> class.
    /// </summary>
    /// <param name="commandIndex">Optional command index provider (defaults to <see cref="NullCommandIndexProvider.Instance"/>).</param>
    public NullPluginRuntime(ICommandIndexProvider? commandIndex = null)
    {
        CommandIndex = commandIndex ?? NullCommandIndexProvider.Instance;
    }

    /// <inheritdoc />
    public ICommandIndexProvider CommandIndex { get; }

    /// <inheritdoc />
    public void Initialize(PluginInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Services.AddSingleton<ICommandIndexProvider>(CommandIndex);
        context.Services.AddSingleton<IPluginRuntime>(this);
        context.Services.AddSingleton(context.Options);

        foreach (var entry in CommandIndex.GetEntries(context.Paths))
        {
            context.RegisterPlaceholderCommand(entry);
        }
    }
}
