using Dotrack.Abstractions.Commands;

namespace Dotrack.Core.Hosting.Commands;

/// <summary>
/// Built-in <c>config</c> parent command grouping configuration inspection and mutation subcommands.
/// Renders subcommand help when invoked directly without a subcommand.
/// </summary>
[Command("config", Description = "Inspect and manage layered configuration.")]
public sealed class ConfigCommand : CommandBase;
