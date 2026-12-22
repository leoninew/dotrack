English | [简体中文](AGENTS.zh-CN.md)

# Dotrack Repository Agent Instructions

## Project Scope

Dotrack is a modular, plugin-based CLI platform foundation built on modern .NET (dual LTS: `net8.0` and `net10.0`). It comprises the contract and packaging SDK, command engine, native NuGet plugin runtime (supporting public and private feeds), and host application. This repository contains no domain-specific business plugins.

Read these before starting work:
1. [README.md](README.md)
2. [docs/roadmap.md](docs/roadmap.md) (confirmed scope boundaries and M1–M4 roadmap)
3. [docs/background-audit.md](docs/background-audit.md) (root-cause audit of two archived prototypes to avoid repeating past mistakes)

## Architectural Hard Constraints

- **Dual Target Framework Support**: Core libraries, SDK, runtime, and CLI tool must target both `net8.0` and `net10.0`. Both targets must pass verification.
- **Contract Purity**: `Dotrack.Abstractions` must never leak underlying CLI parser library types or mix in unrelated general-purpose utilities.
- **No External SDK Subprocesses or Virtual `.csproj` Files**: Plugin installation, upgrade, uninstallation, and listing must use native `NuGet.Protocol` and Dotrack's own registry/directory management—never manipulate virtual `.csproj` files via `Process.Start("dotnet", ...)`.
- **No Premature DI Container Builds**: The plugin registration entry point explicitly receives `IConfiguration`, `IServiceCollection`, and host context. Never clone or call `BuildServiceProvider()` during registration.
- **Native Dependency Isolation**: Load plugins via native .NET `AssemblyLoadContext` + `AssemblyDependencyResolver` (reading each plugin's `.deps.json`) while strictly enforcing the minimal host-shared contract whitelist.
- **Standard Streams & Exit Code Contract**: Write business output exclusively to `stdout` (supporting `--output text|json`) and all logs/diagnostics to `stderr`. Accurately propagate process exit codes (`0` success, `1` runtime error, `2` usage/validation error, `130` cancellation/interrupt).
- **No Static Global Coupling**: Core paths, configuration, and loaders must be injected via abstractions. Never hardcode `Assembly.GetEntryAssembly()`, which breaks testability and orphans user directories when renamed.
- **Central Package Management & Strict Compilation**: Manage all NuGet package versions centrally in `Directory.Packages.props`; adhere to `Nullable=enable` and `TreatWarningsAsErrors=true` in `Directory.Build.props`.

## Engineering & Documentation Conventions

- Accompany new code changes with corresponding unit and contract tests; place test-only fake plugins in `tests/` and never ship them in release packages.
- Use Bash syntax and `bash` code blocks for command and script examples in documentation, and forward slashes for Windows paths.
- Strictly distinguish implemented capabilities from planned ones; when documentation conflicts with code, treat code as the source of truth and update the documentation accordingly.
- Verification baseline: `dotnet build Dotrack.sln` and `dotnet test Dotrack.sln` (covering all target frameworks).
