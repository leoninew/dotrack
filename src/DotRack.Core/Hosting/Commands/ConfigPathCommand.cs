using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Core.Configuration;

namespace DotRack.Core.Hosting.Commands;

/// <summary>
/// Built-in <c>config path</c> subcommand displaying all resolved host directories and active configuration file paths with sources.
/// </summary>
[Command("path", Description = "Display resolved host directories and active configuration file paths.")]
public sealed class ConfigPathCommand(IConfigManager configManager) : CommandBase<ConfigCommand>
{
    /// <inheritdoc />
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var paths = configManager.Paths;
        var snapshot = configManager.Snapshot;
        var activeProfileFile = paths.GetProfileConfigFilePath(snapshot.ActiveProfile);

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                Home = new { Path = paths.HomeDirectory, Source = paths.HomeSource },
                Config = new { Path = paths.ConfigDirectory, Source = paths.ConfigSource },
                Data = new { Path = paths.DataDirectory, Source = paths.DataSource },
                Plugins = new { Path = paths.PluginsDirectory, Source = paths.PluginsSource },
                Cache = new { Path = paths.CacheDirectory, Source = paths.CacheSource },
                BaseConfigFile = paths.BaseConfigFilePath,
                ActiveProfile = snapshot.ActiveProfile,
                ActiveProfileSource = snapshot.ActiveProfileSource,
                ActiveProfileFile = activeProfileFile,
            });
            return Task.FromResult(ExitCodes.Success);
        }

        context.Output.WriteResultLine($"Home            : {paths.HomeDirectory} ({paths.HomeSource})");
        context.Output.WriteResultLine($"Config          : {paths.ConfigDirectory} ({paths.ConfigSource})");
        context.Output.WriteResultLine($"Data            : {paths.DataDirectory} ({paths.DataSource})");
        context.Output.WriteResultLine($"Plugins         : {paths.PluginsDirectory} ({paths.PluginsSource})");
        context.Output.WriteResultLine($"Cache           : {paths.CacheDirectory} ({paths.CacheSource})");
        context.Output.WriteResultLine($"Base Config     : {paths.BaseConfigFilePath}");
        context.Output.WriteResultLine($"Active Profile  : {snapshot.ActiveProfile} ({snapshot.ActiveProfileSource})");
        context.Output.WriteResultLine($"Profile Config  : {activeProfileFile}");
        return Task.FromResult(ExitCodes.Success);
    }
}
