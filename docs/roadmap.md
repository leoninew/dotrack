English | [简体中文](roadmap.zh-CN.md)

# Dotrack Scope & Roadmap

Status: **All M1–M4 milestones implemented and verified across dual targets (`net8.0;net10.0`)**

Target repository: `<workspace>/dotrack` (default branch `develop`)

## 1. Product Positioning & Confirmed Decisions

Dotrack is a modular, plugin-based CLI platform foundation built on modern .NET, providing a unified CLI host, declarative command SDK, native NuGet plugin distribution and isolated runtime (supporting public and private feeds), layered configuration, and diagnostics.

Confirmed core decisions:

| Decision | Conclusion | Rationale |
| --- | --- | --- |
| Name & Command | `Dotrack` / `dotrack` | Repository name `dotrack`; namespace and NuGet package prefix `Dotrack.*` |
| Technical Architecture | Modern .NET in-process plugin architecture | Native `AssemblyLoadContext` + `AssemblyDependencyResolver`; no external `dotnet` SDK subprocesses or virtual `Plugin.csproj` |
| Target Frameworks | **Both .NET 8 LTS and .NET 10 LTS** (`net8.0;net10.0`) | Multi-target `net8.0;net10.0` across core libraries, SDK, runtime, and global tool; built with .NET 10 SDK (see `global.json`) |
| Distribution Sources | NuGet feeds (public & private) + local directory feeds + offline `.nupkg` | Native `NuGet.Protocol` client with private feed authentication |
| Business Plugin Boundary | Zero business plugins included | Repository hosts only the foundation, test-only fake plugins in `tests/`, and minimal examples in `samples/` |
| Sensitive Config Redaction | **Deprioritized (delivered in M4)** | Deferred from M1 to M4 / subsequent polish so core config and plugin capabilities were not blocked |

## 2. Scope Boundaries

### 2.1 In-Scope (Fully Implemented)

1. **Pure Contracts & Packaging SDK (`Dotrack.Abstractions`, `Dotrack.Sdk`)**
   - Public contracts completely hide the underlying CLI parser library, staying minimal, stable, and SemVer-governed.
   - Explicit plugin entry point (`IDotrackPlugin` / `Configure(IPluginBuilder)`) passes `IConfiguration`, `IServiceCollection`, and host context directly, forbidding premature `BuildServiceProvider()` during registration.
   - Command execution context supplies `CancellationToken`, strictly separated `stdout`/`stderr`, structured output abstractions, and standard exit codes.
   - `Dotrack.Sdk` ships built-in MSBuild `.props`/`.targets`: `dotnet pack` automatically emits `dotrack-plugin.json` (declaring `id`, `version`, `hostApiVersion`, `entry`, `commands` summary, `checksum`, etc.) and packages `.deps.json` alongside full runtime/native assets (stripping host-shared contracts), eliminating handwritten `.nuspec` files and MSBuild hacks.

2. **Command Engine (`Dotrack.Core`)**
   - Declarative command, argument, and option modeling with strongly typed conversion (numbers, enums, paths, collections, defaults, required checks) and explicit positional `Order`.
   - Startup/registration duplicate command and option collision detection; invoking a parent command without a subcommand renders help by default.
   - Unified error handling and standard exit codes: `0` success, `1` runtime error, `2` usage/validation error, `130` cancellation (`Ctrl+C`).
   - `stdout` reserved for business output (`--output text|json`); `stderr` for logs and progress.

3. **Native NuGet Plugin Manager & Isolated Runtime (`Dotrack.Plugins`)**
   - Replaces virtual `.csproj` and `dotnet` subprocesses with native `NuGet.Protocol` search, SemVer2 (including prerelease) resolution, download, and verification.
   - Private NuGet feed support: V3/V2 feeds, local directory feeds, offline `.nupkg`; Basic / PAT / API Key / environment-variable injection and opt-in `nuget.config` compatibility; `source add/remove/list/enable/disable`.
   - Independent registry (`plugins.json`) + versioned isolated directories (`<home>/plugins/<id>/<version>/`), with atomic installation and upgrade transactions (stage & verify manifest/`hostApiVersion` → atomic activation with automatic rollback on failure).
   - `AssemblyLoadContext` + `AssemblyDependencyResolver` (parsing each plugin's `.deps.json`) isolation, solving `Refit`, source generators, and native library loading.
   - Command-index cache + on-demand lazy loading: `help`/`version`/`config`/`source`/`plugin`/`doctor` load zero business plugins; executing a business command activates only the matching plugin.
   - Per-plugin fault isolation (marks broken plugins `degraded` with actionable guidance without blocking the host or `plugin uninstall`); `plugin link` / `unlink` for local build directory debugging.

4. **Host Application & Reusable Foundation (`Dotrack.Host`)**
   - Published as a `dotnet tool` (`dotrack`) while allowing external teams to reference `Dotrack.*` NuGet packages to assemble custom white-label hosts.
   - User home directory decoupled from the entry assembly name, adhering to OS directory conventions with explicit `DOTRACK_HOME` override.
   - Layered configuration (defaults → base config → active profile → environment variables → CLI flags) with multi-profile support and `config get/set/unset/list/reset/path` (`--show-source`).
   - Built-in commands: `version`, `config`, `source`, `plugin`, `doctor`, plus Stage 0 `--no-plugin` (and matching environment variable) evaluated before plugin loading.

5. **Automated Verification (`tests/`, `samples/`)**
   - Interface-driven core components free of static global coupling (no direct `Assembly.GetEntryAssembly()`).
   - Unit, integration, and end-to-end contract test suites (test fake plugins reside solely in `tests/` and never ship with release packages).

### 2.2 Explicit Non-Goals

- No built-in or maintained domain-specific business plugins (databases, packaging, releases, ERP metadata, etc. live in separate repositories).
- No web plugin marketplace, remote configuration server, or hosted control plane.
- No cross-language out-of-process plugin protocol (focused on the .NET in-process experience).
- No silent background self-updater or OS-level process sandbox in initial releases.

## 3. Phased Evolution Roadmap

### M1: Contracts, Command Engine & Host Skeleton (Completed)

**Goal**: Establish a compilable, testable, dual-target (`net8.0;net10.0`) 5-project layered skeleton with built-in host commands and execution contracts.

- Set up layered solution (`Dotrack.Abstractions`, `Dotrack.Core`, `Dotrack.Sdk`, `Dotrack.Plugins`, `Dotrack.Host`, and test projects) with `Directory.Packages.props` central package management.
- Implement `Dotrack.Abstractions` contracts and `Dotrack.Core` command engine (strongly typed binding, explicit positional order, validation, conflict detection, parent command help, `CancellationToken`, exit codes, `stdout`/`stderr` separation, and `text|json` output).
- Implement `Dotrack.Host` skeleton: `DOTRACK_HOME` resolution, multi-profile layered configuration, `config get/set/unset/list/reset/path`, `version`, and early-parsed `--no-plugin`.
- **Acceptance Criteria**: `dotnet build` and `dotnet test` pass cleanly on both `net8.0` and `net10.0`; non-zero exit codes and `Ctrl+C` (`130`) propagate accurately to the OS process; `--output json` pipes cleanly with zero log contamination on `stdout`.

### M2: Isolated Runtime & SDK Auto-Packaging Loop (Completed)

**Goal**: Complete the offline end-to-end loop: author plugin → `dotnet pack` → local install/link → lazy execution → fault isolation.

- Finalize `dotrack-plugin.json` manifest specification and `hostApiVersion` compatibility rules.
- Implement `Dotrack.Sdk` MSBuild `.props`/`.targets`: auto-generate manifests and pack `.deps.json` plus runtime/native dependencies while excluding host-shared contracts.
- Implement `Dotrack.Plugins` core runtime: `plugins.json` registry, versioned plugin directories, command-index cache, native `AssemblyLoadContext` + `AssemblyDependencyResolver` lazy loading, and per-plugin degradation isolation.
- Implement `plugin link / unlink / list / info / enable / disable` and offline `.nupkg` installation.
- **Acceptance Criteria**: E2E tests verify (1) standard plugins and plugins with complex dependencies (`Refit` or conflicting versions) run isolated without colliding with the host; (2) `--help`/`version`/`config` load zero plugins; (3) corrupt or API-incompatible plugins are blocked/degraded without breaking `plugin uninstall` or healthy plugins; (4) both `net8.0` and `net10.0` hosts load matching targets cleanly.

### M3: Native NuGet Client & Private Feed Lifecycle (Completed)

**Goal**: Support public and private NuGet feed authentication, resolution, atomic install/upgrade/rollback, and system diagnostics.

- Implement `source add / remove / list / enable / disable` and private feed auth (Basic / PAT / API Key / environment variables / `nuget.config` compatibility).
- Implement atomic `plugin install / upgrade / uninstall` via `NuGet.Protocol` (full SemVer2 and prerelease support, checksum verification, automatic rollback leaving zero dirty state, and cache control).
- Implement `doctor` diagnostics (validating `DOTRACK_HOME`, configuration validity, source connectivity, installed plugin integrity, index consistency, and load state).
- **Acceptance Criteria**: Automated E2E integration tests pass against both local directory feeds and a local private NuGet service (e.g., BaGet), covering auth failure diagnostics, prerelease installs, upgrades, interrupted/corrupt-checksum rollback, and `doctor` issue detection.

### M4: Developer Experience, Polish & Release Baseline (Completed)

**Goal**: Complete developer ergonomics, secondary product enhancements, and release pipelines to meet the first public release standard.

- Shell autocompletion (PowerShell / Bash / Zsh).
- Plugin scaffolding (`dotrack plugin init`) and `samples/` (`MinimalPlugin` + `WhiteLabelHost`).
- **Low-priority enhancement**: Sensitive configuration redaction (default masking for token/password/secret keys with `--reveal`).
- Living documentation (architecture, plugin development guide, private sources & ops guide) and packaging/release scripts + CI pipelines.
- **Acceptance Criteria**: In a clean environment following the docs, a developer can install the host via `dotnet tool`, scaffold and pack a plugin, publish to a private feed, and install/run it in under 5 minutes; full dual-target test suite passes.

## 4. Finalized & Implemented Technical Decisions

All pre-M1 open technical decisions have been finalized in [docs/architecture.md](architecture.md) and delivered across M1–M4:

1. **Underlying CLI Parser**: Selected `System.CommandLine` 2.0 GA, strictly encapsulated in `Dotrack.Core` (reflection unit tests enforce zero leakage in both `Dotrack.Abstractions` and `Dotrack.Core` public APIs).
2. **Host-Shared Contract Boundary**: Strictly limited to 5 whitelisted assemblies (`Dotrack.Abstractions`, `Microsoft.Extensions.{DI,Configuration,Logging}.Abstractions`, and `Microsoft.Extensions.Primitives`, `8.0.x` baseline).
3. **Private Feed Credential Strategy**: Implemented 5-level cross-platform credential resolution (`--password-stdin`/`--password-env` > convention env vars > `secretRef: env:<VAR>` > Windows DPAPI / Keyring / explicit POSIX `0600` > opt-in `nuget.config`).
4. **Plugin Package Layout**: Finalized `dotrack-plugin.json` Schema v1 + `dotrack/<tfm>/` dual-target payload layout (including `.deps.json` and `runtimes/`) with automatic `Dotrack.Sdk` packing and static validation.
