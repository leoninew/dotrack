using System.Reflection;
using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Host;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotRack.Abstractions.Plugins;

/// <summary>
/// Provides explicit registration access to host configuration, dependency injection services,
/// host metadata, and command registration during plugin initialization.
/// Implementations and plugins must not call <c>BuildServiceProvider()</c> during registration.
/// </summary>
public interface IPluginBuilder
{
    /// <summary>
    /// Gets the layered host configuration available during plugin registration.
    /// </summary>
    IConfiguration Configuration { get; }

    /// <summary>
    /// Gets the service collection used to register plugin services before the host builds the final container once.
    /// </summary>
    IServiceCollection Services { get; }

    /// <summary>
    /// Gets metadata describing the current DotRack host.
    /// </summary>
    IHostMetadata Host { get; }

    /// <summary>
    /// Gets the resolved host directory paths.
    /// </summary>
    IHostPaths Paths { get; }

    /// <summary>
    /// Registers a declarative command type with the command engine.
    /// </summary>
    /// <typeparam name="TCommand">The command type implementing <see cref="ICommand"/>.</typeparam>
    /// <returns>The current plugin builder instance.</returns>
    IPluginBuilder AddCommand<TCommand>()
        where TCommand : class, ICommand;

    /// <summary>
    /// Registers a declarative command type with the command engine.
    /// </summary>
    /// <param name="commandType">The command type implementing <see cref="ICommand"/>.</param>
    /// <returns>The current plugin builder instance.</returns>
    IPluginBuilder AddCommand(Type commandType);

    /// <summary>
    /// Scans an assembly and registers all public non-abstract declarative command types decorated with
    /// <see cref="CommandAttribute"/>.
    /// </summary>
    /// <param name="assembly">The assembly to scan.</param>
    /// <returns>The current plugin builder instance.</returns>
    IPluginBuilder AddCommandsFromAssembly(Assembly assembly);

    /// <summary>
    /// Registers a programmatic command using a fluent <see cref="ICommandBuilder"/>.
    /// </summary>
    /// <param name="name">The primary command name.</param>
    /// <param name="configure">An action that configures the command definition.</param>
    /// <returns>The current plugin builder instance.</returns>
    IPluginBuilder AddCommand(string name, Action<ICommandBuilder> configure);
}
