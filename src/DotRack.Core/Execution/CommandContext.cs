using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Host;
using DotRack.Abstractions.Output;
using DotRack.Abstractions.Security;
using DotRack.Core.Output;
using DotRack.Core.Security;
using Microsoft.Extensions.Configuration;

namespace DotRack.Core.Execution;

/// <summary>
/// Runtime implementation of <see cref="ICommandContext"/> created per command invocation.
/// </summary>
public sealed class CommandContext : ICommandContext
{
    private readonly IReadOnlySet<string> _suppliedOptionNames;
    private readonly IReadOnlyDictionary<string, object?> _optionValues;
    private readonly IReadOnlyDictionary<string, object?> _argumentValues;

    /// <summary>
    /// Initializes a new instance of the <see cref="CommandContext"/> class.
    /// </summary>
    public CommandContext(
        OutputFormat format,
        IOutputWriter output,
        IServiceProvider services,
        IConfiguration configuration,
        IHostMetadata host,
        IHostPaths paths,
        bool isVerbose,
        string activeProfile,
        IReadOnlyList<string> unmatchedTokens,
        IReadOnlySet<string> suppliedOptionNames,
        IReadOnlyDictionary<string, object?> optionValues,
        IReadOnlyDictionary<string, object?> argumentValues,
        ICommandStreams? streams = null,
        ISecretStore? secrets = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(activeProfile);
        ArgumentNullException.ThrowIfNull(unmatchedTokens);
        ArgumentNullException.ThrowIfNull(suppliedOptionNames);
        ArgumentNullException.ThrowIfNull(optionValues);
        ArgumentNullException.ThrowIfNull(argumentValues);

        Format = format;
        Output = output;
        Streams = streams ?? new InjectedCommandStreams(
            fallbackOutputWriter: output.StandardOutput,
            fallbackErrorWriter: output.StandardError);
        Secrets = secrets ?? new CrossPlatformSecretStore(paths, output.StandardError);
        Services = services;
        Configuration = configuration;
        Host = host;
        Paths = paths;
        IsVerbose = isVerbose;
        ActiveProfile = activeProfile;
        UnmatchedTokens = unmatchedTokens;
        _suppliedOptionNames = suppliedOptionNames;
        _optionValues = optionValues;
        _argumentValues = argumentValues;
    }

    /// <inheritdoc />
    public OutputFormat Format { get; }

    /// <inheritdoc />
    public IOutputWriter Output { get; }

    /// <inheritdoc />
    public ICommandStreams Streams { get; }

    /// <inheritdoc />
    public ISecretStore Secrets { get; }

    /// <inheritdoc />
    public IServiceProvider Services { get; }

    /// <inheritdoc />
    public IConfiguration Configuration { get; }

    /// <inheritdoc />
    public IHostMetadata Host { get; }

    /// <inheritdoc />
    public IHostPaths Paths { get; }

    /// <inheritdoc />
    public bool IsVerbose { get; }

    /// <inheritdoc />
    public string ActiveProfile { get; }

    /// <inheritdoc />
    public IReadOnlyList<string> UnmatchedTokens { get; }

    /// <inheritdoc />
    public bool HasOption(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _suppliedOptionNames.Contains(name.Trim());
    }

    /// <inheritdoc />
    public bool TryGetOptionValue<T>(string name, out T? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (_optionValues.TryGetValue(name.Trim(), out var raw))
        {
            return TryCastValue(raw, out value);
        }

        value = default;
        return false;
    }

    /// <inheritdoc />
    public bool TryGetArgumentValue<T>(string name, out T? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var key = name.Trim();
        if (_argumentValues.TryGetValue(key, out var raw))
        {
            return TryCastValue(raw, out value);
        }

        foreach (var (argName, argVal) in _argumentValues)
        {
            if (string.Equals(argName, key, StringComparison.OrdinalIgnoreCase))
            {
                return TryCastValue(argVal, out value);
            }
        }

        value = default;
        return false;
    }

    private static bool TryCastValue<T>(object? raw, out T? value)
    {
        if (raw is null)
        {
            value = default;
            return !typeof(T).IsValueType || Nullable.GetUnderlyingType(typeof(T)) is not null;
        }

        if (raw is T typed)
        {
            value = typed;
            return true;
        }

        value = default;
        return false;
    }
}
