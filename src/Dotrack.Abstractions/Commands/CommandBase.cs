namespace Dotrack.Abstractions.Commands;

/// <summary>
/// Base class for declarative Dotrack commands.
/// Group-only parent commands may inherit from this class without overriding <see cref="ExecuteAsync"/>,
/// allowing the command engine to automatically render help when invoked directly.
/// </summary>
public abstract class CommandBase : ICommand
{
    /// <inheritdoc />
    public virtual Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(ExitCodes.Success);
    }
}

/// <summary>
/// Base class for declarative subcommands nested under <typeparamref name="TParent"/>.
/// </summary>
/// <typeparam name="TParent">The parent command type in the command hierarchy.</typeparam>
public abstract class CommandBase<TParent> : CommandBase
    where TParent : class, ICommand
{
}
