using System.Reflection;
using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Host;
using Dotrack.Abstractions.Plugins;
using Dotrack.Core.Commands;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dotrack.Core.Hosting;

/// <summary>
/// Default <see cref="IPluginBuilder"/> implementation connecting a plugin's <see cref="IDotrackPlugin.Configure"/>
/// call to the host's shared <see cref="IServiceCollection"/>, <see cref="IConfiguration"/>, and <see cref="CommandRegistry"/>
/// without ever prematurely calling <c>BuildServiceProvider()</c>.
/// Supports deferred transactional commit (<c>deferCommit: true</c>) so a plugin that throws mid-way through
/// <see cref="IDotrackPlugin.Configure"/> leaves host services and command registrations completely untouched.
/// </summary>
public sealed class CorePluginBuilder : IPluginBuilder
{
    private readonly CommandRegistry _targetCommands;
    private readonly IServiceCollection _targetServices;
    private readonly bool _deferCommit;
    private readonly List<Action<CommandRegistry>> _stagedCommandActions = [];
    private readonly ServiceCollection? _stagedServices;
    private bool _committed;

    /// <summary>
    /// Initializes a new instance of the <see cref="CorePluginBuilder"/> class.
    /// </summary>
    public CorePluginBuilder(
        IConfiguration configuration,
        IServiceCollection services,
        IHostMetadata host,
        IHostPaths paths,
        CommandRegistry commands,
        bool deferCommit = false)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(commands);

        Configuration = configuration;
        _targetServices = services;
        Host = host;
        Paths = paths;
        _targetCommands = commands;
        _deferCommit = deferCommit;

        if (deferCommit)
        {
            _stagedServices = new ServiceCollection();
            Services = _stagedServices;
        }
        else
        {
            Services = services;
        }
    }

    /// <inheritdoc />
    public IConfiguration Configuration { get; }

    /// <inheritdoc />
    public IServiceCollection Services { get; }

    /// <inheritdoc />
    public IHostMetadata Host { get; }

    /// <inheritdoc />
    public IHostPaths Paths { get; }

    /// <inheritdoc />
    public IPluginBuilder AddCommand<TCommand>()
        where TCommand : class, ICommand
    {
        ApplyOrStage(static registry => registry.AddCommand<TCommand>());
        return this;
    }

    /// <inheritdoc />
    public IPluginBuilder AddCommand(Type commandType)
    {
        ArgumentNullException.ThrowIfNull(commandType);
        ApplyOrStage(registry => registry.AddCommand(commandType));
        return this;
    }

    /// <inheritdoc />
    public IPluginBuilder AddCommandsFromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ApplyOrStage(registry => registry.AddCommandsFromAssembly(assembly));
        return this;
    }

    /// <inheritdoc />
    public IPluginBuilder AddCommand(string name, Action<ICommandBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        ApplyOrStage(registry => registry.AddCommand(name, configure));
        return this;
    }

    /// <summary>
    /// Validates and commits staged command and service registrations into the host when created with <c>deferCommit: true</c>.
    /// </summary>
    public void Commit()
    {
        if (!_deferCommit || _committed)
        {
            return;
        }

        // Pre-validate the plugin's own command registrations in an isolated registry before mutating the host.
        var validationRegistry = new CommandRegistry();
        foreach (var action in _stagedCommandActions)
        {
            action(validationRegistry);
        }

        _ = validationRegistry.Build();

        // Commit commands and services atomically into the host once validation succeeds.
        foreach (var action in _stagedCommandActions)
        {
            action(_targetCommands);
        }

        if (_stagedServices is not null)
        {
            foreach (var descriptor in _stagedServices)
            {
                _targetServices.Add(descriptor);
            }
        }

        _committed = true;
    }

    private void ApplyOrStage(Action<CommandRegistry> action)
    {
        if (_deferCommit)
        {
            _stagedCommandActions.Add(action);
        }
        else
        {
            action(_targetCommands);
        }
    }
}
