English | [简体中文](architecture.zh-CN.md)

# Dotrack Architecture Design

Status: **Implemented and verified across M1–M4 and `v0.0.2` (`HostApiVersion 0.2`) for dual targets (`net8.0;net10.0`)**

Related docs: [README](../README.md) · [Plugin Development Guide](plugin-development.md) · [Private Sources & Operations Guide](private-sources-and-ops.md) · [Scope & Roadmap](roadmap.md) · [Prototype Audit](background-audit.md) · [Repository Conventions](../AGENTS.md)

## 1. Architectural Goals & Core Constraints

Dotrack is a modular, plugin-based CLI platform foundation targeting modern .NET dual LTS releases (`net8.0` and `net10.0`). This architecture directly addresses empirical defects found in two archived prototypes (`devcloud-cli` and `pomelo-cli`) and enforces the following hard constraints:

- **Dual Target Framework Support**: Core libraries, SDK, runtime, global tool, and test suites all target `net8.0;net10.0`. The build environment uses the .NET 10 SDK (`global.json` pins the valid feature band `10.0.100` with `rollForward: "latestFeature"`).
- **Contract Purity**: `Dotrack.Abstractions` must not reference or leak any underlying CLI parser library or NuGet client types, nor mix in domain utility helpers.
- **Native NuGet Distribution**: Completely eliminates virtual `Plugin.csproj` files and `Process.Start("dotnet", ...)` subprocesses in favor of `NuGet.Protocol` and an independent registry with atomic lifecycle transactions.
- **No Premature DI Container Builds**: `IDotrackPlugin.Configure(IPluginBuilder)` explicitly receives `IConfiguration`, `IServiceCollection`, and host context. Cloning or calling `BuildServiceProvider()` during registration is prohibited.
- **Default Isolation & Lazy Loading**: Plugins load inside isolated `AssemblyLoadContext` + `AssemblyDependencyResolver` instances sharing only a minimal explicit contract whitelist. A manifest-backed command index enables zero-plugin-load built-in commands and on-demand single-plugin activation.
- **Standard Streams & Exit Code Contract**: `stdout` carries business output exclusively (supporting `--output text|json`, `IOutputWriter.Flush()`, and raw binary `ICommandStreams`), while logs and diagnostics write exclusively to `stderr` (with layered `logging:level` configuration). Process exit codes strictly propagate `0` (success), `1` (runtime error), `2` (usage/validation error), `130` (cancellation/interrupt), and pass through any custom `0–255` exit code returned by commands.
- **Testability & Zero Static Coupling**: Paths, configuration, text/raw standard streams (`ICommandStreams`), plugin secret storage (`ISecretStore`), source credential storage, and plugin loaders are all injected through interfaces—never hardcoding `Assembly.GetEntryAssembly()` or silently falling back to the global process `Console` in tests.

## 2. Module Topology & Repository Layout

### 2.1 5-Project Dependency Topology

```text
               Dotrack.Abstractions (net8.0;net10.0)
               [Pure contracts; depends only on ME.DI/Configuration/Logging.Abstractions 8.0.x]
                        ▲                       ▲
                        │                       │
        Dotrack.Core (net8.0;net10.0)   Dotrack.Plugins (net8.0;net10.0)
        [Command engine (encapsulates       [Manifest / Registry / Command index /
         System.CommandLine), layered        ALC isolated loading / Degradation /
         config, paths, streams & output,    NuGet.Protocol + plugin/source/doctor]
         DotrackHostBuilder + version/config]
                        ▲                       ▲
                        └───────────┬───────────┘
                                    │
                        Dotrack.Host (net8.0;net10.0)
                        [Thin dotnet tool entry point: dotrack]

Referenced exclusively by plugin projects (never by the host):
Dotrack.Sdk ──► Transitively supplies Dotrack.Abstractions + MSBuild .props/.targets + static manifest scanner Task
```

### 2.2 White-Label Host Reuse Design

In the .NET toolchain, a project with `<PackAsTool>true</PackAsTool>` produces a `DotnetTool` package that other projects cannot consume via `<PackageReference>` as a library. To support both installing the official `dotrack` global tool and embedding `Dotrack.*` in custom white-label hosts:

- Reusable host bootstrapping (`DotrackHostBuilder`), path resolution, 5-layer configuration, stream isolation, and built-in `version`/`config` commands live in `Dotrack.Core`.
- The plugin runtime, `IPluginRuntime` extension registrations, and built-in `plugin`/`source`/`doctor` commands live in `Dotrack.Plugins`.
- `Dotrack.Host` keeps only a razor-thin `Program.cs` (`Task<int> Main`, OS signal bridging, and `dotrack` brand metadata) packaged as a `dotnet tool`.
- External white-label hosts simply reference `Dotrack.Core` + `Dotrack.Plugins` and configure application name, environment variable prefix, home directory name, and default NuGet feeds via `DotrackHostBuilder`.

### 2.3 Repository Structure

```text
dotrack/
├── global.json                       # sdk.version: "10.0.100", rollForward: "latestFeature"
├── Directory.Build.props             # Nullable=enable, TreatWarningsAsErrors=true, Analyzers
├── Directory.Packages.props          # Central package management (with TransitivePinning)
├── Dotrack.sln
├── docs/
│   ├── roadmap.md
│   ├── background-audit.md
│   ├── architecture.md               # This document
│   ├── plugin-development.md         # Plugin development, debugging, and packaging guide
│   ├── private-sources-and-ops.md    # Private sources, credentials, config, and ops guide
│   ├── usage/                        # End-user manuals (EN / ZH)
│   ├── intent/                       # SpecFlow intent records
│   ├── plan/                         # SpecFlow plan records
│   ├── task/                         # SpecFlow task records
│   └── verification/                 # SpecFlow verification records
├── src/
│   ├── Dotrack.Abstractions/         # Commands/, Output/, Security/, Plugins/, Host/
│   ├── Dotrack.Core/                 # Commands/, Parsing/, Execution/, Output/, Security/, Configuration/, Completion/, Hosting/
│   ├── Dotrack.Sdk/                  # build/Dotrack.Sdk.{props,targets}, Tasks/
│   ├── Dotrack.Plugins/              # Manifest/, Registry/, Loading/, Installation/, Sources/, NuGet/, Diagnostics/, Scaffolding/, Commands/
│   └── Dotrack.Host/                 # Program.cs, DotrackApplication.cs (ToolCommandName=dotrack)
├── tests/
│   ├── Dotrack.Abstractions.Tests/   # Contract purity reflection assertions and type boundary tests
│   ├── Dotrack.Core.Tests/           # Command engine, binding, conflict detection, validation, stream isolation, redaction, and completion unit tests
│   ├── Dotrack.Plugins.Tests/        # Manifest, registry, ALC isolation, degradation, private NuGet source, scaffolding, and diagnostics tests
│   ├── Dotrack.Host.Tests/           # Dual-target real subprocess E2E and samples/ E2E tests
│   └── TestPlugins/                  # Test-only fake plugins (excluded from Dotrack.sln and release packages)
├── samples/                          # MinimalPlugin and WhiteLabelHost samples
├── scripts/                          # Release packaging (pack-release.sh) and clean-environment E2E verification (verify-e2e.sh)
└── .github/workflows/                # Cross-platform (Linux/Windows/macOS) dual-target CI pipelines
```

## 3. Command Engine & Parser Encapsulation

### 3.1 Parser Selection

Dotrack adopts **`System.CommandLine` 2.0 GA** as its underlying command parsing kernel and **strictly encapsulates it inside `Dotrack.Core`**.

| Evaluation Axis | `System.CommandLine` 2.0 (Selected) | `McMaster.Extensions.CommandLineUtils` 5.x |
| --- | --- | --- |
| Official Status & Maintenance | Official Microsoft GA (stabilized alongside .NET 10; powers the `dotnet` CLI) | Lightweight individual community maintenance |
| Stream Isolation & Testability | `InvocationConfiguration.Output`/`Error` natively accept `TextWriter` with zero `Console` coupling | Requires custom `IConsole` adapter wrapping |
| Cancellation & Interrupts | `ProcessTerminationTimeout` natively bridges `SIGINT`/`SIGTERM` to `CancellationToken` | Requires manual signal and exit-code bridging |
| Shell Autocompletion | Built-in `ParseResult.GetCompletions()` (wrapped in `Dotrack.Core/Completion/` as `completion`/`__complete`) | No built-in completion protocol |
| Contract Isolation Cost | Minimal low-level primitives (`Command`/`Option<T>`/`Argument<T>`/`SetAction`) | Attribute binding tightly couples to library types, negating benefits once isolated |

### 3.2 Zero Contract Leakage & Behavioral Corrections

1. **Zero-Leakage Gate**: `Dotrack.Abstractions` declares only Dotrack-owned attributes and interfaces (`[Command]`, `[Option]`, `[Argument(Order = ...)]`, `ICommand`, `CommandBase`, `CommandBase<TParent>`, `ICommandContext`, `ExitCodes`, `OutputFormat`, `IOutputWriter`, `ICommandStreams`, `ISecretStore`, `SecretStoreOptions`, `SecretStoreException`). `Dotrack.Abstractions.Tests` enforces via reflection that assembly references contain neither `System.CommandLine` nor `NuGet.*`.
2. **Exit Code Normalization**:
   - By default, `System.CommandLine` returns `1` for parse errors and swallows certain exception semantics in its default exception handler.
   - `Dotrack.Core` sets `InvocationConfiguration.EnableDefaultExceptionHandler = false` and enforces unified mapping in its execution wrapper:
     - `ParseResult.Errors.Count > 0`, argument conversion failures, `DataAnnotations` / `IValidatableObject` validation failures, or `CommandUsageException` → formatted error written to `stderr`, exit code **`2`**;
     - `OperationCanceledException` (including `Ctrl+C` / `SIGINT` / `SIGTERM`) → exit code **`130`**;
     - Any other unhandled exception → diagnostic error written to `stderr` (full stack trace with `--verbose`), exit code **`1`**;
     - Normal command return → passed through verbatim (`0` for success; wrapper/forwarding commands may return any custom **`0–255`** exit code such as `42`, `127`, or `255`, propagated accurately to the OS process exit code).
3. **Default Help & Version Overrides**:
   - Replaces `RootCommand`'s default `VersionOption` with a unified `version` command and `--version` option (supporting `--output text|json`).
   - Grouping parent commands without their own execution logic automatically render their help text to `stdout` and return `0` when invoked directly.

### 3.3 Global Option Collision Prevention & `devcloud-cli` Parity Constraints

Based on an empirical audit of the `devcloud-cli` prototype foundation and all 12 of its business plugins, the command engine enforces the following capabilities and boundaries:

- **Global Option Collision Rules**:
  - Host global options (`--output`, `--profile`, `--verbose`, `--no-plugin`) **never claim single-letter short aliases** (apart from `-h`/`-?` for help, `-o`/`-p`/`-v` are reserved for commands to avoid colliding with common flags like `-o|--output` file paths or `-o|--overwrite`).
  - Host output format supports `--output`, its long alias `--output-format`, and the `DOTRACK_OUTPUT` environment variable.
  - **Local Subcommand Shadowing**: When a plugin subcommand explicitly declares its own `--output` (for example `curl --output out.bin`), that local `--output` shadows the host's global `--output` without conflict; users can still specify the host output format via `--output-format json` or `DOTRACK_OUTPUT=json`.
- **Multi-Level Command Trees**: Supports arbitrary nesting via `CommandBase<TParent>` (or `[ParentCommand]`) as well as fluent programmatic registration via `IPluginBuilder`. Registration detects duplicate sibling command names, command alias collisions, and option alias collisions within a command.
- **Positional Arguments & Explicit Ordering**: `[Argument(Order = ...)]` mandates explicit non-negative, unique order indices; multi-value variadic positional arguments (`T[]` / `IReadOnlyList<T>`) are permitted only at the highest `Order`.
- **Option Semantics & Syntax Boundaries**:
  - Supports boolean switches (`bool`), strongly typed single-value options (`string`, numeric types, enums, `Guid`, `TimeSpan`, `DateTimeOffset`, `Uri`, `FileInfo`/`DirectoryInfo`, nullable types, and defaults), and multi-value options (repeated flags such as `-H "A:1" -H "B:2"`).
  - Multi-value options enforce `AllowMultipleArgumentsPerToken = false` so trailing positional arguments (e.g., `curl -H "A:1" https://example.com`) are never accidentally consumed.
  - Option aliases are case-sensitive (`-O` vs `-o` and `-u` vs `-U` do not collide), with conflict detection using `StringComparer.Ordinal`.
  - Supports multi-character single-dash short aliases (e.g., `-pv|--product-version`, `-fv`, `-sv`) and pipe-delimited templates like `"-k|--key"` (auto-trimmed on parse), while preserving POSIX bundling for non-colliding single-letter flags (e.g., `-rq`).
  - Nullable properties combined with `ICommandContext.HasOption(string name)` replace legacy `CommandContainer.GetOption(...).HasValue()`.
  - Optional `[Command(AllowUnmatchedTokens = true)]` exposes passthrough tokens via `ICommandContext.UnmatchedTokens`.
- **`--` Passthrough Separator Contract**:
  - `Stage0ArgumentParser` halts early parsing immediately upon encountering `--`, guaranteeing that `--no-plugin`, `--help`, `-h`, `--version`, `--output`, `--output-format`, `--profile`, and `--verbose` after `--` never trigger host bootstrap switches.
  - `CommandEngine` (`System.CommandLine` 2.0) forwards every token after `--` (including host-reserved options, unknown flags, and nested `--`) verbatim to the target command (`ICommandContext.UnmatchedTokens` when `AllowUnmatchedTokens = true`, or a trailing variadic `[Argument]` collection) without host help/version interception. Host global options placed *before* `--` (e.g., `dotrack <cmd> --output json -- --help`) continue to apply normally.
- **Standard Input, Raw Binary Streams & Explicit Flushing (`ICommandStreams` / `IOutputWriter.Flush()`)**:
  - `Dotrack.Abstractions.Output.ICommandStreams` provides `StandardInput` (`TextReader`), redirection detection (`IsInputRedirected` / `IsOutputRedirected` / `IsErrorRedirected`), and raw byte streams (`OpenStandardInput()` / `OpenStandardOutput()` / `OpenStandardError()`), exposed via both `ICommandContext.Streams` and DI.
  - `IOutputWriter.Flush()` explicitly flushes `StandardOutput` and `StandardError` for long-running/streaming output and prevents buffer reordering before switching from text output to raw binary writes within the same invocation (using either text or raw streams per invocation is recommended; avoid interleaving `StandardInput` and `OpenStandardInput()`).
  - The default runtime uses `ConsoleCommandStreams`; when tests or white-label hosts inject custom streams/writers via `DotrackHostBuilder.UseStandardInput(...)` / `UseStandardStreams(...)` / `UseStandardOutput(...)` / `UseStandardError(...)`, `InjectedCommandStreams` bridges them automatically and never falls back to the process-global `Console`.
- **Validation & Precise Attribution**: Before execution, the engine runs `Validator.ValidateObject(command, context, validateAllProperties: true)`, triggering both `DataAnnotations` and `IValidatableObject` cross-field rules with errors attributed accurately to the command name and argument/option name.

### 3.4 Three-Stage Routing & Lazy Loading

```text
args ─► Stage 0 (Early Bootstrap Parsing)
          ├─ Recognizes --no-plugin / DOTRACK_NO_PLUGIN=1|true, --profile, --output/--output-format, --verbose
          └─ If --no-plugin is active: completely skips command index and plugin runtime initialization

     ─► Stage 1 (Built-in Commands + Index-Backed Placeholder Routing)
          ├─ Registers built-in commands: version / config / source / plugin / doctor
          ├─ Registers lightweight top-level placeholder commands from <DataDir>/command-index.json for enabled plugins (no ALC created)
          └─ Invoking --help / version / config / source / plugin / doctor executes directly (zero plugins loaded)

     ─► Stage 2 (On-Demand Single-Plugin Activation)
          ├─ First command token matches an enabled plugin's top-level command (including dotrack <plugin-cmd> --help)
          ├─ Creates a PluginLoadContext for that single plugin only and runs IDotrackPlugin.Configure(IPluginBuilder)
          ├─ Replaces the placeholder node with the plugin's full command subtree, builds the final DI ServiceProvider, and executes via System.CommandLine
          └─ On load/validation failure → marks plugin as degraded, writes actionable diagnostics to stderr, and returns a non-zero exit code
```

## 4. Host-Plugin ALC Shared Contract Whitelist & Isolation Strategy

### 4.1 Explicit Shared Whitelist (Isolated by Default)

Dotrack abandons `PreferSharedTypes=true` and delegates **only 5 cross-boundary contract assemblies** to `AssemblyLoadContext.Default`:

| # | Assembly Name | Reason for Sharing |
| --- | --- | --- |
| 1 | `Dotrack.Abstractions` | Public contracts for plugin entry points, commands, context, output, and exit codes |
| 2 | `Microsoft.Extensions.DependencyInjection.Abstractions` | Plugins register services into the host `IServiceCollection` during `Configure(IPluginBuilder)` |
| 3 | `Microsoft.Extensions.Configuration.Abstractions` | Host passes layered `IConfiguration` into plugins |
| 4 | `Microsoft.Extensions.Logging.Abstractions` | Plugins inject host `ILogger<T>` / `ILoggerFactory` (writing to `stderr`) |
| 5 | `Microsoft.Extensions.Primitives` | `IConfiguration.GetReloadToken()` directly exposes `IChangeToken`; must be shared alongside Configuration Abstractions to prevent type identity splits |

**Explicitly Isolated (Excluded from Whitelist)**: `Dotrack.Core`, `Dotrack.Plugins`, `Dotrack.Host`, `System.CommandLine`, `NuGet.*`, all `Microsoft.Extensions.*` implementation packages (including `Microsoft.Extensions.Http` and `Options`), and every third-party library (`Refit`, `Newtonsoft.Json`, `Polly`, `Spectre.Console`, etc.) are loaded independently inside each plugin's dedicated ALC.

### 4.2 `PluginLoadContext` Resolution Order

1. **Whitelist First**: If the requested `AssemblyName.Name` matches one of the 5 whitelisted assemblies (`OrdinalIgnoreCase`), return `AssemblyLoadContext.Default.LoadFromAssemblyName(assemblyName)` directly (even if the plugin package accidentally bundles a copy, it is never double-loaded).
2. **Plugin-Local Dependencies**: Otherwise, resolve via `AssemblyDependencyResolver.ResolveAssemblyToPath(assemblyName)` (reading the sibling `<Plugin>.deps.json`) and load into the plugin's isolated ALC via `LoadFromAssemblyPath(path)`.
3. **BCL Fallback**: If not found in `.deps.json`, return `null` so the CLR falls back to the `Default` ALC for .NET shared framework BCL assemblies (`Microsoft.NETCore.App`).
4. **Native Library Isolation**: Overrides `LoadUnmanagedDll`, resolving `runtimes/<rid>/native/` native libraries via `AssemblyDependencyResolver.ResolveUnmanagedDllToPath(name)` first and returning `IntPtr.Zero` for OS fallback if unmatched.
5. **Collectibility Option**: Standard single-command CLI invocations default to `isCollectible: false` to avoid third-party static-cache pitfalls; the constructor retains an `isCollectible` parameter for tests and long-running white-label hosts.

### 4.3 Dual-Target Compatibility & `hostApiVersion` Negotiation

- **Abstraction Lower Bound**: `Dotrack.Abstractions` pins `Microsoft.Extensions.*.Abstractions` and `Primitives` to **`8.0.x`** as the minimum LTS contract baseline across both `net8.0` and `net10.0`. Because .NET strong-named assemblies roll forward safely, a `net10.0` host running `10.0.x` abstractions cleanly hosts plugins compiled for `net8.0`, without imposing `10.x` transitive dependencies on `net8.0` hosts.
- **API Compatibility Rules**:
  - `0.x` incubation phase: `plugin.hostApiVersion` must strictly match the host's `Major.Minor` (`HostApiVersion.Current` is `0.2`, so `0.2` accepts only `0.2`).
  - `1.0+` stable phase: Follows SemVer—same `Major` and `host.ApiVersion >= plugin.hostApiVersion`.
  - Incompatible plugins are rejected during `plugin install` and intercepted at runtime before ALC creation, marked `degraded (incompatible-api)`.
- **Fault Degradation Isolation**: Missing files, corrupt manifests, checksum mismatches, incompatible API versions, or initialization exceptions mark only the affected plugin as `degraded` with a diagnostic reason—never blocking host startup, `plugin uninstall`, `doctor`, or other healthy plugins.

## 5. Plugin `.nupkg` Layout, `Dotrack.Sdk` & Manifest Specification

### 5.1 `.nupkg` Internal Layout

Plugins use a dedicated payload directory **`dotrack/<tfm>/`** and declare a custom NuGet package type **`<PackageType>DotrackPlugin</PackageType>`** (modeled after `DotnetTool`'s `tools/<tfm>/any/` layout) instead of stuffing `.deps.json`, dependency DLLs, and `runtimes/` into `lib/<tfm>/`. This eliminates `NU5100`/`NU5128` packing warnings, avoids multi-target `runtimes/` path collisions, and prevents external .NET projects from accidentally consuming a plugin package as a regular library `PackageReference`.

```text
<PackageId>.<Version>.nupkg
├── <PackageId>.nuspec                  # PackageType=DotrackPlugin; SuppressDependenciesWhenPacking=true
├── dotrack-plugin.json                 # Package-root manifest (metadata, TFM map, top-level commands, SHA256 checksum)
└── dotrack/
    ├── net8.0/                         # EnableDynamicLoading=true output unit (5 whitelisted DLLs stripped)
    │   ├── <PluginAssembly>.dll
    │   ├── <PluginAssembly>.deps.json  # Complete dependency graph for AssemblyDependencyResolver (native Refit support, etc.)
    │   ├── <Dependency>.dll
    │   └── runtimes/
    │       ├── win-x64/native/...
    │       ├── linux-x64/native/...
    │       └── osx-arm64/native/...
    └── net10.0/
        ├── <PluginAssembly>.dll
        ├── <PluginAssembly>.deps.json
        ├── <Dependency>.dll
        └── runtimes/...
```

### 5.2 `Dotrack.Sdk` Automation (Implemented)

Plugin projects simply reference `Dotrack.Sdk`—no handwritten `.nuspec` or copy-pasted MSBuild packing scripts required:

1. **Automatic Build Properties (`build/Dotrack.Sdk.props`)**: Automatically enables `<EnableDynamicLoading>true</EnableDynamicLoading>`, `<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>`, `<IncludeBuildOutput>false</IncludeBuildOutput>`, `<SuppressDependenciesWhenPacking>true</SuppressDependenciesWhenPacking>`, and `<PackageType>DotrackPlugin</PackageType>`.
2. **Automatic Whitelist Stripping**: Excludes the 5 host-shared contract assemblies from the packaged runtime payload.
3. **Read-Only Static Scanner MSBuild Task (`System.Reflection.MetadataLoadContext`)**: Inspects compiled output at build and pack time **without executing any plugin code**, automatically performing:
   - Validation that exactly one public, non-abstract `IDotrackPlugin` implementation exists;
   - Discovery of top-level `[Command]` types (and optional assembly-level declarations) with duplicate command name checks;
   - Verification that the plugin does not reference host internal assemblies (`Dotrack.Core` / `Dotrack.Plugins` / `Dotrack.Host`);
   - Generation of a local `dotrack-plugin.json` in each TFM output directory (ready for `dotrack plugin link <dir>`) and aggregation of all targets into the package-root `dotrack-plugin.json` alongside `dotrack/<tfm>/` assets during `dotnet pack`.

### 5.3 `dotrack-plugin.json` Manifest Schema v1

```json
{
  "schemaVersion": 1,
  "id": "Acme.Tools.MyPlugin",
  "version": "1.2.0-beta.1",
  "displayName": "My Plugin",
  "description": "Example Dotrack plugin.",
  "authors": ["Acme Team"],
  "hostApiVersion": "0.2",
  "minHostVersion": "0.0.2",
  "targets": {
    "net8.0": {
      "assembly": "dotrack/net8.0/Acme.Tools.MyPlugin.dll",
      "depsFile": "dotrack/net8.0/Acme.Tools.MyPlugin.deps.json",
      "entryType": "Acme.Tools.MyPlugin.MyPluginEntry",
      "sha256": "<hex-sha256>"
    },
    "net10.0": {
      "assembly": "dotrack/net10.0/Acme.Tools.MyPlugin.dll",
      "depsFile": "dotrack/net10.0/Acme.Tools.MyPlugin.deps.json",
      "entryType": "Acme.Tools.MyPlugin.MyPluginEntry",
      "sha256": "<hex-sha256>"
    }
  },
  "commands": [
    {
      "name": "deploy",
      "aliases": ["dep"],
      "description": "Deploy artifacts to target environment."
    }
  ],
  "checksum": {
    "algorithm": "SHA256",
    "filesHash": "<deterministic-payload-sha256>"
  }
}
```

- **Path Convention**: `targets.<tfm>.assembly` and `depsFile` are forward-slash relative paths anchored to the directory containing `dotrack-plugin.json`. Local build outputs used by `plugin link` simply specify sibling filenames (e.g., `"Acme.Tools.MyPlugin.dll"`), allowing linked and installed plugins to share the exact same loader path.
- **Dual-Target TFM Selection**:
  - A `net10.0` host selects `targets["net10.0"]` first and automatically falls back to `targets["net8.0"]` if `net10.0` is absent.
  - A `net8.0` host selects `targets["net8.0"]` only (rejecting `net10.0`-only packages with a clear message indicating `.NET 10` is required).
- **Integrity Verification**: `checksum.filesHash` is a deterministic second-level SHA-256 digest over per-file SHA-256 hashes sorted by canonical forward-slash relative path in Ordinal ascending order. Installation enforces that manifest `id`/`version` match `.nuspec`.

### 5.4 Registry & Atomic Installation Transactions (Implemented)

- Directory layout: `<DataDir>/plugins.json` (plugin registry), `<DataDir>/command-index.json` (top-level command index cache), and `<DataDir>/plugins/<id>/<version>/` (versioned isolated extraction directory).
- Atomic transaction flow: Download/read `.nupkg` to a temp directory → extract into a staging directory → verify `.nuspec`, manifest, `hostApiVersion`, SHA-256 checksums, and top-level command collisions (forbidding overrides of built-in commands or collisions with enabled plugins) → atomically move to the target version directory and replace `plugins.json` and `command-index.json` via temporary files. Any failure cleans up staging and preserves the previous installed version intact.

## 6. Native NuGet Source Management & Cross-Platform Credentials (Implemented)

### 6.1 Source Boundaries

- **Dotrack-Managed Sources (`<ConfigDir>/sources.json`)**: Managed via `dotrack source add/remove/list/enable/disable`. Seeds only public `nuget.org` on first run (can be disabled or removed without re-seeding). Supports NuGet V3/V2 public and private feeds as well as local directory sources without mutating the machine's global `NuGet.Config`.
- **Offline `.nupkg` Installation**: Extracts and validates directly via `NuGet.Packaging.PackageArchiveReader` without network access.
- **Opt-In `nuget.config` Compatibility**: Disabled by default to prevent ambient machine feeds from hijacking resolution. Enabled explicitly via `--nuget-config <path>`, `DOTRACK_NUGET_CONFIG`, or `plugins.useNuGetConfig=true`, reading via `NuGet.Configuration.Settings` with `%ENV%` expansion and `NuGetPackageSourceCredentials_<Name>` support.

### 6.2 Authentication Protocols

- **Basic / PAT**: Builds `NuGet.Configuration.PackageSourceCredential`, compatible with GitHub Packages, Azure Artifacts, Nexus, Artifactory, GitLab, Gitea, BaGet, and similar feeds.
- **API Key / Bearer Token**: Injects `X-NuGet-ApiKey` (configurable custom header name) or `Authorization: Bearer <token>` through an internal `DelegatingHandler`.
- **NuGet Credential Provider (Optional)**: Integrates standard `CredentialService` discovery; non-interactive by default to avoid hanging CI pipelines, allowing interactive auth only when `--interactive` is passed.

### 6.3 Cross-Platform Credential Resolution Priority (Highest to Lowest)

`sources.json` never stores plaintext passwords. Credentials resolve in the following deterministic order:

1. **Command-Level Secure Input**: `--password-stdin` or `--password-env <VAR>` (keeps secrets out of shell history and process argument lists).
2. **Dotrack Convention Environment Variables (Preferred for CI, Zero Disk Persistence)**: `DOTRACK_SOURCE_<NORMALIZED_NAME>_USERNAME` / `_PASSWORD` / `_TOKEN` / `_API_KEY` (source name uppercased, non-`[A-Z0-9]` replaced with `_`), plus compatibility with `NuGetPackageSourceCredentials_<Name>`.
3. **Environment Reference in `sources.json` (Recommended Persisted Form)**: e.g., `"secretRef": "env:CORP_NUGET_PAT"`.
4. **Local Credential Store (`ICredentialStore`)**:
   - **Windows**: Encrypted via DPAPI (`ProtectedData`, `DataProtectionScope.CurrentUser`) into `<ConfigDir>/credentials.json`.
   - **macOS / Linux**: Prefers system Keychain / Secret Service; headless containers and SSH sessions prompt users to switch to `env:` and only write `<ConfigDir>/credentials.json` with POSIX `0600` permissions when `--store-password-in-clear-text` is explicitly passed (emitting a `stderr` security warning on startup if permissions are too broad).
5. **Standard `nuget.config` Fallback**: Active only when `nuget.config` compatibility mode is explicitly opted into.

### 6.4 Scoped Plugin Secret Storage (`ISecretStore`, Implemented)

To prevent business plugins from saving sensitive credentials in plaintext `config.json` while isolating them from host NuGet source credentials, `Dotrack.Abstractions.Security` defines the pure `ISecretStore` contract (`SetSecret` / `TryGetSecret` / `DeleteSecret` / `ListKeys`), `SecretStoreOptions`, and `SecretStoreException`, exposed via both `ICommandContext.Secrets` and a DI singleton:

- **Physical Isolation & Path-Traversal Protection**: `Dotrack.Core`'s default `CrossPlatformSecretStore` persists each scope to its own `<ConfigDir>/secrets/<scope>.json` file, strictly isolated from `<ConfigDir>/credentials.json` and plaintext `config.json`. `scope` is validated against `^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$`, rejects `..` and path separators, and normalizes to lowercase.
- **Cross-Platform Protection Semantics**:
  - **Windows**: Encrypted with DPAPI (`ProtectedData`, `DataProtectionScope.CurrentUser`) and written atomically.
  - **macOS / Linux**: Uses the injectable `ISecretKeyring` first; when no keyring is available (e.g., headless containers or CI), throws `SecretStoreException` by default rather than silently writing plaintext, falling back to atomic POSIX `0600` file storage only when the caller explicitly passes `SecretStoreOptions { AllowClearTextFallback = true }` (warning to `stderr` with `chmod 600` guidance if overly permissive permissions are detected on read).
- **Injectable Replacement**: White-label hosts and tests can replace the default store via `DotrackHostBuilder.UseSecretStore(ISecretStore)`.

## 7. Host Path Abstraction & 5-Layer Configuration

### 7.1 `IHostPaths` Cross-Platform Directory Strategy

Host directories are completely decoupled from the entry assembly filename and injected via `IHostPaths`:

- **Explicit Override (Highest Priority)**: When `DOTRACK_HOME` (or a white-label host's custom prefix) is set, all directories consolidate beneath it:
  - `ConfigDirectory` = `<DOTRACK_HOME>/config`
  - `DataDirectory` = `<DOTRACK_HOME>/data` (`plugins.json`, `command-index.json`, `plugins/`)
  - `CacheDirectory` = `<DOTRACK_HOME>/cache`
- **Default Platform Conventions (When `DOTRACK_HOME` Is Unset)**:
  - **Windows**: `%LOCALAPPDATA%/dotrack/{config,data,cache}` (falling back to `%USERPROFILE%/.dotrack/...`)
  - **macOS**: Config/Data under `~/Library/Application Support/dotrack/{config,data}`, Cache under `~/Library/Caches/dotrack`
  - **Linux**: Follows the XDG Base Directory Specification (`$XDG_CONFIG_HOME/dotrack`, `$XDG_DATA_HOME/dotrack`, `$XDG_CACHE_HOME/dotrack`, falling back to `~/.config/dotrack`, `~/.local/share/dotrack`, `~/.cache/dotrack`)

Run `dotrack config path` (supports `--output text|json`) to inspect all resolved directories and their active source.

### 7.2 5-Layer Configuration Precedence & Source Tracking

Layers merge from lowest to highest priority (later layers override earlier ones), tracking the provenance of every key for `config get/list --show-source`:

1. **Defaults**: Built-in host defaults (e.g., `output:format=text`, `activeProfile=default`).
2. **Base Config**: `<ConfigDirectory>/config.json`.
3. **Active Profile**: `<ConfigDirectory>/profiles/<profile>.json` (active profile resolution order: `--profile` > `DOTRACK_PROFILE` > `activeProfile` in `config.json` > `"default"`).
4. **Environment Variables**: `DOTRACK_*` (`__` maps to nested hierarchy separators, e.g., `DOTRACK_OUTPUT__FORMAT=json`).
5. **CLI Global Options**: Explicit flags passed on the current invocation (e.g., `--output json`, `--verbose`).

Built-in `config` subcommands: `get <key>`, `set <key> <value>` (also supports batch `k=v` pairs), `unset <key>`, `list` (`--show-source`, `--output text|json`, `--format table|env`), `reset`, and `path`. `config get` and `config list` mask sensitive keys (`token`, `password`, `passwd`, `secret`, `apikey`, `connectionstring`, `privatekey`, `credential`, and standalone segment `pat`) as `********` by default, with `--reveal` to inspect plaintext values.

**Log Level Configuration (`logging:level`)**: `DotrackHostBuilder` reads `logging:level` from merged configuration (environment variable `DOTRACK_LOGGING__LEVEL`, or `<PREFIX>LOGGING__LEVEL` for white-label hosts) to set the minimum level for `StderrLoggerProvider`. Default is `Warning`; valid values are `Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical`, and `None` (case-insensitive; pure numeric values are rejected). Invalid values fail fast with exit code `2` (`doctor` tolerantly falls back to `Warning`). Enabling `--verbose` ensures the minimum level is at most `Debug` without downgrading an explicitly configured `Trace`. All logs write strictly to `stderr` with immediate per-line `Flush()`, keeping `--output json` pipelines clean and long-running logs real-time.

## 8. Engineering Baseline & Verification Strategy

- **`global.json` Baseline**: Pins `"version": "10.0.100"` with `"rollForward": "latestFeature"` so the .NET 10 SDK builds both `net8.0` and `net10.0`.
- **Central Package Management & Strict Compilation**: `Directory.Packages.props` locks all dependency versions (`CentralPackageTransitivePinningEnabled=true`); `Directory.Build.props` enforces `Nullable=enable`, `TreatWarningsAsErrors=true`, `EnforceCodeStyleInBuild=true`, and `EnableNETAnalyzers=true`.
- **Dual-Target Quality Gate**: Every milestone verification requires zero warnings and 100% passing tests across both `net8.0` and `net10.0`:

```bash
dotnet build Dotrack.sln
dotnet test Dotrack.sln
```

- **Contract & E2E Coverage**:
  - `Dotrack.Abstractions.Tests` asserts via reflection zero references to parser libraries or NuGet packages.
  - `Dotrack.Host.Tests` launches real subprocesses for both `net8.0` and `net10.0` build outputs to verify exit codes `0`/`1`/`2`/`130` and arbitrary `0–255` custom exit-code passthrough, lossless `ICommandStreams` raw binary `stdin`→`stdout`/`stderr` piping, `--` argument passthrough, `DOTRACK_LOGGING__LEVEL` and `--output json` stream purity, cross-process isolated plugin `ISecretStore` persistence, and Stage 0 `--no-plugin` interception.
