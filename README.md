English | [简体中文](README.zh-CN.md)

# Dotrack

A modular, plugin-based CLI platform foundation built on modern .NET (`net8.0` / `net10.0`).

Dotrack provides a self-contained single-file CLI host (`dotrack`), a declarative plugin development SDK, an isolated plugin runtime (`AssemblyLoadContext`) supporting both NuGet feeds and bundled plugins, multi-profile layered configuration, cross-platform secret storage, shell autocompletion, and `doctor` diagnostics. This repository contains only the platform foundation and minimal samples—no domain-specific business plugins.

## Installation

Install the self-contained single-file `dotrack` binary without preinstalling the `.NET SDK` (verifies GitHub Release `checksums.txt` SHA-256 by default):

**Linux / macOS:**

```bash
curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | sh
dotrack plugin install <plugin-id>
```

**Windows (PowerShell):**

```powershell
irm https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.ps1 | iex
dotrack plugin install <plugin-id>
```

You can also install plugins during setup by passing `--with <pluginId>` (or setting `$env:DOTRACK_WITH = '<pluginId>'` before piping on Windows). Developers with the .NET 8 or .NET 10 SDK installed can alternatively install Dotrack as a .NET global tool:

```bash
dotnet tool install -g Dotrack.Host
```

## Built-in Commands

All built-in commands support `--output text|json`, `--profile <name>`, and `--no-plugin` (safe troubleshooting mode):

| Command | Purpose |
| --- | --- |
| `dotrack version` | Show host version, runtime framework, and `HostApiVersion` |
| `dotrack plugin <init\|install\|upgrade\|link\|unlink\|list\|info\|enable\|disable\|uninstall>` | Scaffold plugins, install/upgrade with rollback, link local builds, and manage plugin state |
| `dotrack source <add\|remove\|list\|enable\|disable>` | Manage public/private NuGet feeds and local directory sources |
| `dotrack config <get\|set\|unset\|list\|reset\|path>` | Manage multi-profile layered configuration (sensitive keys masked by default) |
| `dotrack doctor [--skip-network] [--strict]` | Verify path permissions, config syntax, plugin SHA-256 integrity, and command index |
| `dotrack completion <powershell\|bash\|zsh>` | Generate shell autocompletion scripts |

## 5-Package Architecture

| Package | Responsibility |
| --- | --- |
| `Dotrack.Abstractions` | Public contracts (`HostApiVersion 0.2`: commands, output, standard streams, secret storage, and plugin metadata) |
| `Dotrack.Core` | Command engine, multi-profile layered configuration, redacted logging, cross-platform secret store, and `DotrackHostBuilder` |
| `Dotrack.Plugins` | Manifest validation, lazy `AssemblyLoadContext` loading, `[bundled]` plugin discovery, NuGet client, and `doctor` |
| `Dotrack.Sdk` | Automatic plugin packaging MSBuild targets and `MetadataLoadContext` static contract scanning |
| `Dotrack.Host` | Official `dotrack` CLI entry point |

## Building and Verifying from Source

Prerequisite: .NET 10 SDK (see `global.json`), dual-targeting `net8.0` and `net10.0`.

```bash
dotnet build Dotrack.sln -c Release
dotnet test Dotrack.sln -c Release --no-build
bash scripts/verify-e2e.sh      # Run pack -> scaffold -> install -> doctor E2E verification under an isolated DOTRACK_HOME
```

## Documentation & Samples

- [User Manual](docs/usage/README.md) — end-user guide for installing Dotrack, managing plugins, configuring private sources, and troubleshooting
- [Plugin Development Guide](docs/plugin-development.md) — declarative commands, DI, streams, `ISecretStore`, local linking, and `Dotrack.Sdk` packaging
- [Private Sources, Configuration & Operations Guide](docs/private-sources-and-ops.md) — NuGet source auth, 5-level credential resolution, multi-profile config, shell completion, and `doctor`
- [Architecture Design](docs/architecture.md) — module topology, command engine contracts, ALC isolation whitelist, and manifest schema
- [Scope & Roadmap](docs/roadmap.md) — product boundaries and M1–M4 milestones
- [Minimal Plugin & White-Label Host Samples](samples/README.md) ([MinimalPlugin](samples/MinimalPlugin/README.md) / [WhiteLabelHost](samples/WhiteLabelHost/README.md))
- [Repository Development Conventions](AGENTS.md)

## Contributing, Security & License

- [Contributing Guide](CONTRIBUTING.md)
- [Security Policy](SECURITY.md)
- [MIT License](LICENSE)
