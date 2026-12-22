English | [简体中文](CONTRIBUTING.zh-CN.md)

# Contributing to Dotrack

Thank you for your interest in contributing to **Dotrack**!

## Development Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (see `global.json`) — projects dual-target `net8.0` and `net10.0` (CI installs both .NET 8 and .NET 10 LTS SDKs).
- Git and Bash (Git Bash on Windows) for helper scripts.

## Repository Conventions

Before making changes, please review:
- [AGENTS.md](AGENTS.md) — core architectural constraints and engineering rules.
- [docs/architecture.md](docs/architecture.md) — platform design and package boundaries.
- [docs/plugin-development.md](docs/plugin-development.md) — plugin contract details.

Key rules to keep in mind:
- Keep `Dotrack.Abstractions` free of CLI parser library types and unrelated utilities.
- Never invoke `dotnet` subprocesses or virtual `.csproj` files for plugin management; use `NuGet.Protocol` directly.
- Never call `BuildServiceProvider()` during plugin registration.
- Keep `stdout` reserved for command output (`--output text|json`) and `stderr` for logs/diagnostics.
- Follow `Nullable=enable` and `TreatWarningsAsErrors=true` across both `net8.0` and `net10.0`.

## Workflow

1. Fork the repository and branch from **`develop`** (our default integration branch).
2. Make focused changes with accompanying unit and/or E2E tests.
3. Verify locally before opening a Pull Request:
   ```bash
   dotnet build Dotrack.sln -c Release
   dotnet test Dotrack.sln -c Release --no-build
   bash scripts/verify-e2e.sh
   ```
4. Keep documentation updated in both English and Simplified Chinese when changing user-facing behavior or CLI commands.
5. Open a Pull Request targeting `develop` and fill out the PR template.

## Commit Messages

Use Conventional Commits (for example: `feat(core): ...`, `fix(plugins): ...`, `docs(usage): ...`).

## Code of Conduct

Please note that this project follows the [Contributor Covenant Code of Conduct](CODE_OF_CONDUCT.md).
