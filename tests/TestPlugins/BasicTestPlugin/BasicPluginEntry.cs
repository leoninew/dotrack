using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Abstractions.Plugins;
using DotRack.Abstractions.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DotRack.TestPlugins.Basic;

[PluginMetadata("DotRack.TestPlugins.Basic", DisplayName = "Basic Test Plugin")]
public sealed class BasicPluginEntry : IDotRackPlugin
{
    public void Configure(IPluginBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var greetingPrefix = builder.Configuration["basic:prefix"] ?? "Hello";
        builder.Services.AddSingleton(new GreetingFormatter(greetingPrefix));
        builder.AddCommand<HelloCommand>();
        builder.AddCommand<HelloSubCommand>();
        builder.AddCommand<HelloPipeCommand>();
        builder.AddCommand<HelloForwardCommand>();
        builder.AddCommand<HelloLogExitCommand>();
        builder.AddCommand<HelloSecretCommand>();
    }
}

public sealed class GreetingFormatter(string prefix)
{
    public string Format(string name) => $"{prefix}, {name}!";
}

[Command("hello", Aliases = ["hi"], Description = "Greet a user from BasicTestPlugin.")]
public sealed class HelloCommand(GreetingFormatter formatter) : CommandBase
{
    [Option("-n|--name", Description = "Name to greet.")]
    public string Name { get; set; } = "DotRack";

    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var message = formatter.Format(Name);

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new { Message = message, Plugin = "BasicTestPlugin" });
        }
        else
        {
            context.Output.WriteResultLine(message);
        }

        return Task.FromResult(ExitCodes.Success);
    }
}

[Command("sub", Description = "Nested subcommand under hello.")]
public sealed class HelloSubCommand : CommandBase<HelloCommand>
{
    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Output.WriteResultLine("hello-sub");
        return Task.FromResult(ExitCodes.Success);
    }
}

[Command("pipe", Description = "Echo raw binary stdin bytes to stdout and optionally stderr.")]
public sealed class HelloPipeCommand : CommandBase<HelloCommand>
{
    private static readonly byte[] StderrBinaryPrefix = [0xFA, 0x00, 0xFE, 0xFF];

    [Option("--also-stderr", Description = "Also emit a raw binary payload containing stdin bytes to stderr.")]
    public bool AlsoStderr { get; set; }

    [Option("--require-redirected", Description = "Fail unless stdin, stdout, and stderr are redirected.")]
    public bool RequireRedirected { get; set; }

    public override async Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (RequireRedirected &&
            (!context.Streams.IsInputRedirected || !context.Streams.IsOutputRedirected || !context.Streams.IsErrorRedirected))
        {
            context.Output.WriteError("Expected stdin, stdout, and stderr to be redirected.");
            return ExitCodes.RuntimeError;
        }

        byte[] payload;
        using (var input = context.Streams.OpenStandardInput())
        using (var buffer = new MemoryStream())
        {
            await input.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            payload = buffer.ToArray();
        }

        context.Output.Flush();

        using (var output = context.Streams.OpenStandardOutput())
        {
            await output.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        if (AlsoStderr)
        {
            using var error = context.Streams.OpenStandardError();
            await error.WriteAsync(StderrBinaryPrefix, cancellationToken).ConfigureAwait(false);
            await error.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await error.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        return ExitCodes.Success;
    }
}

[Command("forward", Description = "Forward unmatched tokens after --.", AllowUnmatchedTokens = true)]
public sealed class HelloForwardCommand : CommandBase<HelloCommand>
{
    [Option("-t|--target", Description = "Target environment.")]
    public string? Target { get; set; }

    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new
            {
                Target,
                Format = context.Format.ToString(),
                context.ActiveProfile,
                context.IsVerbose,
                Tokens = context.UnmatchedTokens,
            });
        }
        else
        {
            context.Output.WriteResultLine(string.Join('|', context.UnmatchedTokens));
        }

        return Task.FromResult(ExitCodes.Success);
    }
}

[Command("log-exit", Description = "Emit ILogger logs and return a custom exit code.")]
public sealed class HelloLogExitCommand(ILogger<HelloLogExitCommand> logger) : CommandBase<HelloCommand>
{
    [Option("--exit-code", Description = "Custom process exit code (0..255).")]
    public int ExitCode { get; set; } = ExitCodes.Success;

    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        logger.LogTrace("plugin-trace-log");
        logger.LogDebug("plugin-debug-log");
        logger.LogInformation("plugin-info-log");
        logger.LogWarning("plugin-warn-log");

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new { ExitCode, Ok = true });
        }
        else
        {
            context.Output.WriteResultLine($"exit-code:{ExitCode}");
        }

        context.Output.Flush();
        return Task.FromResult(ExitCode);
    }
}

[Command("secret", Description = "Persist and query scoped secrets via ISecretStore.")]
public sealed class HelloSecretCommand : CommandBase<HelloCommand>
{
    [Argument(0, "action", Description = "Operation: set, get, list, or delete.", Required = true)]
    public string Action { get; set; } = string.Empty;

    [Option("--scope", Description = "Isolated secret scope.", Required = true)]
    public string Scope { get; set; } = string.Empty;

    [Option("--key", Description = "Secret key name.")]
    public string? Key { get; set; }

    [Option("--value", Description = "Secret value to store.")]
    public string? Value { get; set; }

    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        switch (Action.Trim().ToLowerInvariant())
        {
            case "set":
                if (string.IsNullOrWhiteSpace(Key) || Value is null)
                {
                    throw new CommandUsageException("Both --key and --value are required for 'set'.", "hello secret");
                }

                context.Secrets.SetSecret(Scope, Key, Value, new SecretStoreOptions { AllowClearTextFallback = true });
                WritePayload(context, new { Action = "set", Scope, Key });
                return Task.FromResult(ExitCodes.Success);

            case "get":
                if (string.IsNullOrWhiteSpace(Key))
                {
                    throw new CommandUsageException("--key is required for 'get'.", "hello secret");
                }

                var foundValue = context.Secrets.TryGetSecret(Scope, Key);
                WritePayload(context, new { Action = "get", Scope, Key, Found = foundValue is not null, Value = foundValue });
                return Task.FromResult(ExitCodes.Success);

            case "list":
                var keys = context.Secrets.ListKeys(Scope);
                WritePayload(context, new { Action = "list", Scope, Keys = keys });
                return Task.FromResult(ExitCodes.Success);

            case "delete":
                if (string.IsNullOrWhiteSpace(Key))
                {
                    throw new CommandUsageException("--key is required for 'delete'.", "hello secret");
                }

                var deleted = context.Secrets.DeleteSecret(Scope, Key);
                WritePayload(context, new { Action = "delete", Scope, Key, Deleted = deleted });
                return Task.FromResult(ExitCodes.Success);

            default:
                throw new CommandUsageException($"Unsupported action '{Action}'. Expected set, get, list, or delete.", "hello secret");
        }
    }

    private static void WritePayload<T>(ICommandContext context, T payload)
    {
        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(payload);
        }
        else
        {
            context.Output.WriteResultLine(payload?.ToString() ?? string.Empty);
        }
    }
}
