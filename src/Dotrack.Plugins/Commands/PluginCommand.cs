using Dotrack.Abstractions.Commands;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>plugin</c> parent command grouping plugin lifecycle management subcommands.
/// Remains available even when <c>--no-plugin</c> is active.
/// </summary>
[Command("plugin", Description = "Install, link, inspect, enable, disable, and uninstall Dotrack plugins.")]
public sealed class PluginCommand : CommandBase;
