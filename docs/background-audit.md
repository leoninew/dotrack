English | [简体中文](background-audit.zh-CN.md)

# Prior Prototype Audit: `devcloud-cli` and `pomelo-cli`

This document summarizes empirical source-code findings from two archived prototypes prior to Dotrack's inception, serving as the basis for architectural decisions and regression prevention.

- First-generation prototype: `<archive>/devcloud-cli`
- Second-generation attempt: `<archive>/pomelo-cli`

## 1. First-Generation Prototype (`devcloud-cli`): Architecture & Defects

### Original Execution Flow
- **Host (`DevCloud.Cli.HostApp`)**: `Host.CreateDefaultBuilder()` layered `appsettings.json` → `appsettings.{ENV}.json` → `~/.<entryAssemblyName>/appsettings.custom.json` → `DC_*` environment variables; loaded plugins via `AddPluginSupport()` inside `ConfigureServices`; built and executed the command tree inside `ApplicationHostedService.StartAsync`.
- **Command Framework (`DevCloud.Cli`)**: Wrapped `Microsoft.Extensions.CommandLineUtils 1.1.1`, declaring command trees with `[Command]`/`[CommandArgument]`/`[CommandOption]` and `Command<TParent>`, with reflection-based binding and `DataAnnotations` validation in `CommandFacade`.
- **Plugin System (`DevCloud.Cli.Plugin`)**: Maintained a 5-line virtual `<EntryAssemblyName>.Plugin.csproj` in the user directory, invoked `Process.Start("dotnet", "add/remove/list package ...")` to manage NuGet packages, and injected custom `Source`/`Assembly` XML attributes into `<PackageReference>`. At startup, loaded DLLs via `McMaster.NETCore.Plugins` (`PreferSharedTypes=true`) from hardcoded paths `<PackageDir>/<name>/<ver>/lib/net6.0/<assembly>` and reflected `ServiceCollectionExtensions.ConfigureCommands(IServiceCollection)`.

### Empirical Source-Code Defects
1. **Swallowed Exit Codes**: `Program.Main` returned `Task` instead of `Task<int>`, and `StartAsync` upcast `Task.FromResult(result)`, silently discarding non-zero exit codes.
2. **Missing Fault Isolation & Broken Switch**: Plugin loading had no exception isolation, so a single broken plugin paralyzed the entire CLI (including `plugin uninstall`). `--no-plugin` was declared inside `StartAsync` (after `ConfigureServices` had already loaded plugins), was never read, and its comment even listed the wrong environment variable prefix (`PC_NO_PLUGIN`).
3. **Startup Anti-Patterns**: `LoadPlugins` cloned services and prematurely called `BuildServiceProvider()`; `ConfigureCommands` omitted `IConfiguration` (received by `PluginResolver.Loading` but never forwarded), forcing plugins to call `BuildServiceProvider()` again; `CommandService` injected `IEnumerable<ICommand>` and eagerly instantiated every plugin command up front.
4. **Fragile Plugin Distribution**: Hard dependency on a local `.NET SDK` subprocess; arguments concatenated by whitespace without escaping; errors only reported when `ExitCode != 0 && stderr.Length > 0` (ignoring errors written to `stdout`); `.nuspec` hardcoded `bin/Debug/net6.0/**`; no manifest, no host API compatibility checks, and no local link debugging.
5. **Obsolete Parser & Leaked Contracts**: Depended on `Microsoft.Extensions.CommandLineUtils 1.1.1` (unmaintained since 2017) and exposed `CommandLineApplication` directly in `ICommand.Configure(...)`; no `CancellationToken`; invoking a parent command silently returned `0`.
6. **Argument Binding Defects**: Supported only `string`, `bool`, and `List<string>`; validation allowed `string[]` while binding assigned `List<string>`, causing runtime type exceptions; positional arguments relied on unstable reflection order; validation errors misreported `CommandFacade` as the type name; no duplicate command conflict detection.
7. **Configuration & Boundary Pollution**: User directory hardcoded to `EntryAssemblyName` (renaming `HostApp` → `HostApp2` orphaned configs and plugins); contract package mixed in graph/XML/BOM utilities; `HostApp` retained a hardcoded reference to `StoragePlugin`; both `Plugin.Tests` and `HostApp.Tests` had zero test files.

## 2. Second-Generation Attempt (`pomelo-cli`): Evolution & Bottlenecks

### Designs Worth Preserving
- Split into `PomeloCli` (SDK), `PomeloCli.Plugins` (runtime), and `PomeloCli.Host` (global tool), supporting three workflows: using the global CLI directly, authoring and publishing NuGet plugins, and referencing the foundation to build custom white-label hosts.
- Isolated package cache (`~/.<host>/nuget` + dedicated `nuget.config`) to avoid polluting global `~/.nuget/packages`.
- Offline `.nupkg` installation (`-n|--nupkg`) and a BaGet-based local private NuGet feed test harness.
- Fixed `Task<int> Main` exit-code propagation, explicit `[Argument(0)]` ordering, and `CancellationToken` support.

### Bottlenecks That Stalled Completion
1. **Still Bound to Virtual `Plugin.csproj` + `dotnet` Subprocesses**: First-time setup required a fragile warm-up flow ("`dotnet add` then `dotnet remove` a base package, then `dotnet restore`" in `Preferences.cs`); `Version.Parse` crashed on prerelease versions; frequently tripped by `NU1102` HTTP caching.
2. **Manual MSBuild Packing Hacks Broke Complex Dependencies**: Every plugin `.csproj` had to copy dozens of lines of an `AddPackDependencies` target stuffing `RuntimeCopyLocalItems` into `_PackageFiles`, dropping `.deps.json` and native/runtime assets and breaking libraries such as `Refit` (documented as a known issue in its README).
3. **Incomplete Runtime & Productization**: Retained `PreferSharedTypes=true` with eager startup loading; `ConfigCommand` was an empty stub returning `0`; lacked command-index lazy loading, fault isolation, and end-to-end contract tests.

## 3. Dotrack Remediation Mapping

| Historical Pain Point | Dotrack Solution |
| --- | --- |
| Virtual `Plugin.csproj` + `dotnet` subprocesses | Native `NuGet.Protocol` client + `plugins.json` registry + atomic installation transactions |
| Handwritten `.nuspec` / MSBuild hacks dropping `.deps.json` (`Refit` broken) | `Dotrack.Sdk` automatic MSBuild targets generating `dotrack-plugin.json` and packing `.deps.json` with runtime/native assets |
| Implicit version collisions under `PreferSharedTypes=true` | Native `AssemblyLoadContext` + `AssemblyDependencyResolver` + minimal explicit shared contract whitelist |
| Eager loading of all plugins + repeated `BuildServiceProvider()` calls | Manifest command-index cache + on-demand lazy loading + explicit `IPluginBuilder` passing `IConfiguration` |
| Single broken plugin paralyzing host / broken `--no-plugin` | Stage 0 early parsing of `--no-plugin` + per-plugin exception degradation isolation (`degraded`) |
| Public contracts leaking the underlying CLI parser | Zero parser dependencies in `Dotrack.Abstractions`; parser fully encapsulated inside `Dotrack.Core` |
