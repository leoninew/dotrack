English | [简体中文](README.zh-CN.md)

# Dotrack User Manual

Dotrack (`dotrack`) is a cross-platform, plugin-extensible CLI tool. It ships with multi-profile configuration, plugin management, source management, shell autocompletion, and environment diagnostics out of the box—while specific domain commands are added by installing plugins.

## Get Started in 3 Steps

### 1. Install Dotrack

Linux / macOS:

```bash
curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | sh
```

Windows (run in PowerShell):

```powershell
irm https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.ps1 | iex
```

Verify the installation:

```bash
dotrack version
```

### 2. Install the Plugins You Need

```bash
dotrack plugin install <plugin-id>
dotrack plugin list
```

If you already know which plugin(s) you want at install time, you can install them in the same step using the installer script (see [Install & Upgrade](en/dotrack/install-and-upgrade.md)).

### 3. Start Using Plugin Commands

Once installed, a plugin's top-level commands appear directly under `dotrack`. Run `dotrack --help` to see all available commands.

## Manual Contents

This manual is organized into two sections: **Dotrack Core** and **Plugins**:

### Dotrack Core

| Guide | Topics |
| --- | --- |
| [Install & Upgrade](en/dotrack/install-and-upgrade.md) | One-line installer scripts, `dotnet tool` installation, version checks, upgrading, uninstalling, and data directories |
| [Configuration & Troubleshooting](en/dotrack/config-and-troubleshooting.md) | Multi-profile configuration, sensitive value masking, shell autocompletion, `doctor` diagnostics, and emergency recovery |

### Plugins

| Guide | Topics |
| --- | --- |
| [Managing Plugins](en/plugins/manage-plugins.md) | Installing, upgrading, enabling/disabling, uninstalling plugins, and linking local build directories |
| [Plugin Sources & Authentication](en/plugins/sources-and-auth.md) | Adding private NuGet feeds or local directory sources and configuring credentials securely |
| [Building Your Own Plugin](en/plugins/build-a-plugin.md) | Scaffolding, debugging, and packaging a custom Dotrack plugin |

## Common Global Options

These options work on all `dotrack` commands and may be placed before or after subcommands:

| Option | Description |
| --- | --- |
| `--profile <name>` | Select the configuration profile for this invocation |
| `--output text\|json` | Switch output format (`--output-format` is an alias; ideal for scripting) |
| `--verbose` | Print detailed diagnostic logs to standard error (`stderr`) |
| `--no-plugin` | Skip all plugins for this run when diagnosing or uninstalling a broken plugin |
