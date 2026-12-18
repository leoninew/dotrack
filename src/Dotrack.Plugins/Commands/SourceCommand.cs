using Dotrack.Abstractions.Commands;

namespace Dotrack.Plugins.Commands;

/// <summary>
/// Built-in <c>source</c> parent command grouping NuGet plugin source management subcommands.
/// Remains available even when <c>--no-plugin</c> is active.
/// </summary>
[Command("source", Description = "Manage NuGet plugin sources and credentials.")]
public sealed class SourceCommand : CommandBase;
