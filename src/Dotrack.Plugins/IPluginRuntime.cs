namespace Dotrack.Plugins;

/// <summary>
/// Runtime abstraction coordinating plugin command index discovery, Stage 1 placeholder registration,
/// and Stage 2 on-demand isolated plugin activation.
/// </summary>
public interface IPluginRuntime
{
    /// <summary>
    /// Gets the command index provider used during Stage 1 routing.
    /// </summary>
    ICommandIndexProvider CommandIndex { get; }

    /// <summary>
    /// Initializes plugin runtime services and Stage 1/2 command routing before the single DI container is built.
    /// Implementations must never call <c>BuildServiceProvider()</c>.
    /// </summary>
    /// <param name="context">The initialization context supplied by the host.</param>
    void Initialize(PluginInitializationContext context);
}
