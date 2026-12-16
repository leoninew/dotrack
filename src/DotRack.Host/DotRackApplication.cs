using DotRack.Abstractions.Commands;
using DotRack.Core.Hosting;
using DotRack.Plugins;

namespace DotRack.Host;

/// <summary>
/// Testable application coordinator for the official <c>dotrack</c> CLI global tool.
/// </summary>
public static class DotRackApplication
{
    /// <summary>
    /// Creates a configured <see cref="DotRackHostBuilder"/> for the official <c>dotrack</c> host
    /// with <see cref="IPluginRuntime"/> wired through <see cref="IPluginBootstrapHook"/>.
    /// </summary>
    public static DotRackHostBuilder CreateHostBuilder(
        IPluginRuntime? pluginRuntime = null,
        PluginHostOptions? pluginOptions = null,
        TextWriter? standardOutput = null,
        TextWriter? standardError = null,
        IReadOnlyDictionary<string, string?>? environmentVariables = null)
    {
        var runtime = pluginRuntime ?? new NullPluginRuntime();
        var options = pluginOptions ?? new PluginHostOptions();

        var builder = new DotRackHostBuilder()
            .UseApplicationName("DotRack")
            .UseCommandName("dotrack")
            .UseEnvironmentVariablePrefix("DOTRACK_")
            .AddPluginBootstrapHook(new PluginRuntimeBootstrapHook(runtime, options));

        if (standardOutput is not null)
        {
            builder.UseStandardOutput(standardOutput);
        }

        if (standardError is not null)
        {
            builder.UseStandardError(standardError);
        }

        if (environmentVariables is not null)
        {
            builder.UseEnvironmentVariables(environmentVariables);
        }

        return builder;
    }

    /// <summary>
    /// Executes the <c>dotrack</c> CLI application and propagates exact <see cref="ExitCodes"/>.
    /// </summary>
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        IPluginRuntime? pluginRuntime = null,
        PluginHostOptions? pluginOptions = null,
        TextWriter? standardOutput = null,
        TextWriter? standardError = null,
        IReadOnlyDictionary<string, string?>? environmentVariables = null,
        Action<DotRackHostBuilder>? configureBuilder = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);

        var builder = CreateHostBuilder(
            pluginRuntime,
            pluginOptions,
            standardOutput,
            standardError,
            environmentVariables);

        configureBuilder?.Invoke(builder);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await builder.RunAsync(args, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return ExitCodes.Cancelled;
        }
    }
}
