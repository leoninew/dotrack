English | [简体中文](plugin-development.zh-CN.md)

# Dotrack Plugin Development Guide

This guide targets Dotrack plugin developers and covers the complete lifecycle from project scaffolding, declarative command authoring, DI/configuration injection, and local link debugging to automatic dual-target packaging with `Dotrack.Sdk`. Every command example and flag matches the current implementation.

## 1. Scaffold a New Plugin Project

Use `dotrack plugin init` to generate a dual-target (`net8.0;net10.0`) plugin project in one command:

```bash
dotrack plugin init Acme.EchoPlugin \
  --dir ./Acme.EchoPlugin \
  --command echo-msg \
  --sdk-version 0.0.3
```

Common options:

- `--dir` / `--output-dir <dir>`: Target directory (defaults to `./<name>` to avoid conflicting with the global `--output text|json` option)
- `--command <name>`: Top-level command name (cannot use reserved host commands: `version`, `config`, `source`, `plugin`, `doctor`, `completion`, `__complete`, `help`)
- `--sdk-version <version>`: `Dotrack.Sdk` NuGet package version (defaults to the current Dotrack host version `0.0.3`, corresponding to `HostApiVersion 0.2`)
- `--force`: Overwrite existing files in the target directory

The generated `.csproj` only needs to reference `Dotrack.Sdk` (which transitively supplies `Dotrack.Abstractions` and activates MSBuild packaging and static scanning):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net8.0;net10.0</TargetFrameworks>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <PackageId>Acme.EchoPlugin</PackageId>
    <Version>0.1.0</Version>
    <Description>Dotrack plugin 'Acme.EchoPlugin'.</Description>
    <PackageReadmeFile>README.md</PackageReadmeFile>
    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Dotrack.Sdk" Version="0.0.3" />
  </ItemGroup>

  <ItemGroup>
    <None Include="README.md" Pack="true" PackagePath="\" />
  </ItemGroup>
</Project>
```

## 2. Implement the Plugin Entry Point (`IDotrackPlugin`)

Each plugin assembly **must expose exactly one** public, non-abstract `IDotrackPlugin` implementation annotated with `[PluginMetadata]`:

```csharp
using Dotrack.Abstractions.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Acme.EchoPlugin;

[PluginMetadata("Acme.EchoPlugin", DisplayName = "Echo Plugin", Description = "Echo messages.")]
public sealed class EchoPlugin : IDotrackPlugin
{
    public void Configure(IPluginBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // NEVER call builder.Services.BuildServiceProvider() inside Configure.
        // To read config, access builder.Configuration directly or inject IConfiguration into services/commands.
        builder.Services.AddSingleton<EchoFormatter>();
        builder.AddCommand<EchoCommand>();
    }
}
```

Hard constraints:

- **Never call `BuildServiceProvider()` early**: The host builds the DI container once after collecting all service registrations. Commands can inject registered services, `IConfiguration`, `ILogger<T>`, etc. directly through their constructors.
- **Never reference host internal packages**: Plugins may depend only on `Dotrack.Abstractions`; referencing `Dotrack.Core`, `Dotrack.Plugins`, or `Dotrack.Host` fails the build/pack automatically with `DOTRACK001`.

## 3. Declarative Commands, Arguments & Multi-Level Command Trees

### 3.1 Top-Level Commands and Subcommands

- Top-level commands inherit from `CommandBase` and carry `[Command("name", Aliases = [...], Description = "...")]`.
- Subcommands inherit from `CommandBase<TParent>` (or carry `[ParentCommand(typeof(TParent))]`) with arbitrary nesting depth.
- Grouping parent commands do not need to override `ExecuteAsync`: invoking a parent command directly automatically renders its help text to `stdout` and returns `0`.

```csharp
using System.ComponentModel.DataAnnotations;
using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;

namespace Acme.EchoPlugin;

[Command("echo-msg", Aliases = ["em"], Description = "Echo a message.")]
public sealed class EchoCommand(EchoFormatter formatter) : CommandBase, IValidatableObject
{
    // Positional arguments require explicit Order (starting at 0; variadic collections allowed only at the highest Order)
    [Argument(0, "message", Description = "Message text.", Required = true)]
    public string Message { get; set; } = string.Empty;

    // Supports "-k|--key" pipe templates, case-sensitive short flags (-O vs -o), and multi-char short aliases (e.g., -pv)
    [Option("-r|--repeat", Description = "Repeat count (1..10).")]
    [Range(1, 10)]
    public int Repeat { get; set; } = 1;

    [Option("-u|--uppercase", Description = "Convert text to uppercase.")]
    public bool Uppercase { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Message))
        {
            yield return new ValidationResult("Message cannot be whitespace.", [nameof(Message)]);
        }
    }

    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var formatted = formatter.Format(Message, Uppercase);
        var lines = Enumerable.Repeat(formatted, Repeat).ToArray();

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new { Message = formatted, Repeat, Lines = lines });
            return Task.FromResult(ExitCodes.Success);
        }

        foreach (var line in lines)
        {
            context.Output.WriteResultLine(line);
        }

        return Task.FromResult(ExitCodes.Success);
    }
}
```

### 3.2 Stream Isolation, Validation, Log Levels & Exit Codes

- **`stdout` vs. `stderr` and Explicit Flushing**: Always write business results to `stdout` via `context.Output.WriteResultLine(...)` / `WriteJson(...)`; warnings, errors, and `ILogger<T>` diagnostics always write to `stderr` so `--output json` pipes remain completely clean. Long-running or streaming commands can call `context.Output.Flush()` to flush both `StandardOutput` and `StandardError`.
- **Configurable `stderr` Log Level (`logging:level`)**: The default minimum log level is `Warning`. Users can configure `logging:level` or set `DOTRACK_LOGGING__LEVEL` (`Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical`, `None`; invalid values return exit code `2`). Passing `--verbose` guarantees the minimum level is at most `Debug` (without downgrading an explicit `Trace`). Every `ILogger` line flushes to `stderr` immediately without polluting `stdout`.
- **Validation**: `DataAnnotations` and `IValidatableObject` run automatically before `ExecuteAsync`; commands can also throw `CommandUsageException` to explicitly report usage errors.
- **Exit Code Contract**:
  - `ExitCodes.Success` (`0`): Completed successfully
  - `ExitCodes.RuntimeError` (`1`): Unhandled runtime exception or general failure
  - `ExitCodes.UsageError` (`2`): Argument parsing, type conversion, validation failure, or `CommandUsageException`
  - `ExitCodes.Cancelled` (`130`): Unhandled `OperationCanceledException` / `Ctrl+C` / `SIGINT` / `SIGTERM`
  - **Arbitrary `0–255` Custom Exit Code Passthrough**: Wrapper or forwarding commands may return a child tool's exit code directly from `ExecuteAsync` (e.g., `42`, `127`, `255`), and the host propagates it verbatim to the OS process exit code. After catching cancellation for graceful cleanup, commands may either return a specific exit code or rethrow `OperationCanceledException` (mapped to `130`).
- **Local Subcommand Shadowing of `--output`**: Host global options claim no single-letter short aliases. If a subcommand declares `-o|--output <file>` (for example, downloading a file), the local `--output` takes precedence automatically while users can still control output format via `--output-format json`.

### 3.3 Standard Input & Raw Binary Streams (`ICommandStreams`)

When reading piped `stdin` or transferring raw binary bytes (including `\0` and non-UTF-8 payloads), use `context.Streams` (or inject `ICommandStreams` via constructor). **Never call static `Console.In` or `Console.OpenStandard*`** directly so unit tests and white-label hosts remain free of global console coupling:

```csharp
using Dotrack.Abstractions.Commands;

[Command("pipe", Description = "Copy raw binary stdin to stdout.")]
public sealed class PipeCommand : CommandBase
{
    public override async Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        // Flush text output before switching to raw binary streams to prevent buffered reordering
        context.Output.Flush();

        using var input = context.Streams.OpenStandardInput();
        using var output = context.Streams.OpenStandardOutput();
        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        return ExitCodes.Success;
    }
}
```

Usage conventions:

- Redirection detection: `context.Streams.IsInputRedirected`, `IsOutputRedirected`, `IsErrorRedirected`; use `context.Streams.StandardInput` for text input.
- **Mixing Text and Raw Streams**: Prefer choosing either text output (`context.Output`) or raw binary streams (`OpenStandardOutput()` / `OpenStandardError()`) per invocation. If you must write text before raw bytes, always call `context.Output.Flush()` first. Similarly, do not interleave reads from `StandardInput` and `OpenStandardInput()` within the same invocation.

### 3.4 `--` Argument Passthrough Contract

Wrapper and remote-forwarding commands can use `--` to separate host/plugin options from forwarded target arguments:

```bash
dotrack run-proxy --output json -t env-a -- --help -h --version --output yaml --no-plugin -- nested
```

- Host global options (`--output json`, `--profile`, `--verbose`) and command options (`-t env-a`) placed *before* `--` take effect normally.
- Every token *after* `--` (including `--help`, `-h`, `--version`, `--output`, `--profile`, `--verbose`, `--no-plugin`, unknown flags, and nested `--`) bypasses both Stage 0 early parsing and command-engine interception and passes verbatim to the command body.
- Commands receive forwarded tokens in either of two ways:
  1. Annotate `[Command("run-proxy", AllowUnmatchedTokens = true)]` and read `context.UnmatchedTokens`.
  2. Declare a trailing variadic positional argument (e.g., `[Argument(0, "args")] public string[] Args { get; set; } = [];`).

### 3.5 Scoped Secret Storage (`ISecretStore`)

Plugins must never write tokens, passwords, or other sensitive credentials into plaintext `config.json`. Use `context.Secrets` (or inject `ISecretStore`) to reuse Dotrack's cross-platform secret store:

```csharp
using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Security;

const string scope = "acme.echo-plugin";
context.Secrets.SetSecret(scope, "api-token", tokenValue, new SecretStoreOptions
{
    // On headless Linux/containers without an available keyring, throws SecretStoreException by default
    // rather than silently saving plaintext; only set true after explicit user consent (atomic POSIX 0600).
    AllowClearTextFallback = allowClearTextFallback,
});

var token = context.Secrets.TryGetSecret(scope, "api-token");
var keys = context.Secrets.ListKeys(scope);
context.Secrets.DeleteSecret(scope, "api-token");
```

Security boundaries and constraints:

- **Isolated Scope Storage**: Persisted under `<ConfigDir>/secrets/<scope>.json`, physically isolated from host NuGet source credentials (`<ConfigDir>/credentials.json`).
- **`scope` Naming Rules**: Must match `^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$` with no `..` or path separators (automatically normalized to lowercase). Using your plugin package ID or a fixed plugin prefix is recommended.
- **Cross-Platform Protection & Error Handling**: Windows encrypts with current-user DPAPI; non-Windows uses the host-injected `ISecretKeyring` first and throws `SecretStoreException` when no keyring is available. Callers should recommend environment variables first, enabling `AllowClearTextFallback = true` (atomic POSIX `0600` file, with automatic `stderr` warning if read permissions are too broad) only with explicit user confirmation.

## 4. Dependency Isolation & 5-Assembly Shared Whitelist

Dotrack loads every plugin using native .NET `AssemblyLoadContext` + `AssemblyDependencyResolver` (driven by the plugin's own `.deps.json`):

1. **Host-Shared Whitelist (5 Assemblies Only, `8.0.x` Baseline)**:
   - `Dotrack.Abstractions.dll`
   - `Microsoft.Extensions.DependencyInjection.Abstractions.dll`
   - `Microsoft.Extensions.Configuration.Abstractions.dll`
   - `Microsoft.Extensions.Logging.Abstractions.dll`
   - `Microsoft.Extensions.Primitives.dll`
2. **Complete Third-Party Isolation**: Libraries referenced by plugins—such as `Refit` (including source-generated interfaces), `Newtonsoft.Json`, differing driver versions, and `runtimes/<rid>/native/` native binaries—load inside the plugin's isolated `PluginLoadContext` without colliding with the host or other plugins.
3. **Automatic Stripping by `Dotrack.Sdk`**: Packing automatically strips the 5 whitelisted DLLs from `dotrack/<tfm>/` while keeping all remaining dependencies and `.deps.json` intact.

## 5. Local Development Debugging (`plugin link` / `unlink`)

During `dotnet build`, `Dotrack.Sdk` generates a local `dotrack-plugin.json` in each TFM output directory so you can link and test directly without repacking:

```bash
# 1. Build the plugin
dotnet build ./Acme.EchoPlugin/Acme.EchoPlugin.csproj -c Release

# 2. Link the target TFM output directory (matching your host's .NET 8 or .NET 10 runtime)
dotrack plugin link ./Acme.EchoPlugin/bin/Release/net10.0

# 3. Invoke the plugin command directly
dotrack echo-msg "Hello from link" --output json

# 4. Unlink (removes only registry and command-index entries; never deletes local source/build files)
dotrack plugin unlink Acme.EchoPlugin
```

> Tip: After editing code and running `dotnet build`, re-run `dotrack plugin link` to sync updated checksums and command summaries (rebuilding automatically refreshes the local `dotrack-plugin.json` SHA-256 on disk; re-linking updates the host registry snapshot).

## 6. Automatic Packaging & Static Scan Error Codes (`Dotrack.Sdk`)

When running `dotnet pack -c Release`, `Dotrack.Sdk` performs **read-only static scanning** via `System.Reflection.MetadataLoadContext` (never executing plugin code) to generate the package-root `dotrack-plugin.json`, `<packageType name="DotrackPlugin" />`, dual-target `dotrack/<tfm>/` payloads, and deterministic SHA-256 checksums with zero `NU5100`/`NU5128` warnings:

```bash
dotnet pack ./Acme.EchoPlugin/Acme.EchoPlugin.csproj -c Release -o ./artifacts
```

Static scan error reference:

| Error Code | Meaning | Resolution |
| --- | --- | --- |
| `DOTRACK001` | Plugin references a host internal assembly (`Dotrack.Core`/`Plugins`/`Host`) | Remove internal package references; keep only `Dotrack.Sdk` / `Dotrack.Abstractions` |
| `DOTRACK002` | No public, non-abstract `IDotrackPlugin` entry class found | Add a `public` non-abstract class implementing `IDotrackPlugin` |
| `DOTRACK003` | Assembly contains multiple `IDotrackPlugin` entry classes | Consolidate into a single plugin entry class |
| `DOTRACK004` | Duplicate top-level `[Command]` name/alias or collision with a reserved host command | Rename the colliding command or alias |

## 7. Dual-Target Publishing & Version Compatibility

- Keep `<TargetFrameworks>net8.0;net10.0</TargetFrameworks>` in `.csproj` so both `.NET 8` and `.NET 10` hosts hit native targets.
- Current Dotrack `0.0.3` corresponds to `HostApiVersion 0.2` (during `0.x` incubation, compatibility requires an exact `Major.Minor` match—build plugins with `Dotrack.Sdk 0.0.3`).
- `net8.0`-only plugins automatically fall back and run on `net10.0` hosts; `net10.0`-only plugins are explicitly blocked on `net8.0` hosts with a message indicating `.NET 10` is required.
- See the complete working minimal example: [samples/MinimalPlugin](../samples/MinimalPlugin/README.md).
