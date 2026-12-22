English | [简体中文](../../zh-CN/dotrack/安装与升级.md)

# Install & Upgrade

Dotrack (`dotrack`) offers three installation methods—choose whichever fits your environment:

| Method | Best For | `.NET SDK` Required? |
| --- | --- | --- |
| **Method 1: One-line installer script** | Fastest daily setup; auto-detects OS/architecture and verifies SHA-256 | No |
| **Method 2: `.NET` global tool** | Machines with `.NET 8 / 10 SDK` that prefer managing tools via `dotnet tool` | Yes |
| **Method 3: Standalone release archive** | Offline/air-gapped networks or manual extraction to a custom path | No |

## Method 1: One-Line Installer Script (Recommended)

The installer scripts live on the repository's default `develop` branch. When run, they detect your OS and CPU architecture, download the latest official release from [Dotrack GitHub Releases](https://github.com/leoninew/dotrack/releases), and verify its SHA-256 checksum.

### Linux / macOS

```bash
curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | sh
```

Installs to `~/.local/bin/dotrack` by default. If your shell reports `dotrack: command not found`, add `~/.local/bin` to your `PATH` and restart your terminal.

Common flags:

```bash
# Install one or more plugins alongside Dotrack (repeat --with for multiple plugins)
curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | sh -s -- --with <plugin-id>

# Pin a specific version or custom installation directory
curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | sh -s -- --version 0.0.3 --install-dir /usr/local/bin

# Force re-downloading and overwriting the same version
curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | sh -s -- --force
```

### Windows

Run in PowerShell:

```powershell
irm https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.ps1 | iex
```

Installs to `%LOCALAPPDATA%/Programs/Dotrack/bin/dotrack.exe` by default and automatically adds that directory to the current user's `PATH`.

To install plugins, pin a version, or change the install directory in piped mode, set environment variables beforehand (PowerShell syntax):

```powershell
# Install plugins alongside Dotrack (comma-separated for multiple plugins)
$env:DOTRACK_WITH = '<plugin-id>'
irm https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.ps1 | iex
```

Other supported variables: `$env:DOTRACK_VERSION = '0.0.3'` (pin version), `$env:DOTRACK_INSTALL_DIR = 'C:/tools/dotrack'` (custom directory), and `$env:DOTRACK_FORCE = '1'` (force overwrite of the same version).

## Method 2: Install as a `.NET` Global Tool

If the .NET 8 or .NET 10 SDK is already installed, you can install via `dotnet tool`:

```bash
dotnet tool install -g Dotrack.Host

# For offline environments, place Dotrack.Host.<version>.nupkg in a local directory:
# dotnet tool install -g Dotrack.Host --add-source ./local-feed
```

## Method 3: Download a Standalone Archive (`.zip` / `.tar.gz`)

Every official release on [Dotrack GitHub Releases](https://github.com/leoninew/dotrack/releases) (tag `v<version>`) includes self-contained single-file archives for 6 platforms plus `checksums.txt`, requiring no `.NET SDK`:

| Platform | Archive Filename |
| --- | --- |
| Windows x64 / ARM64 | `dotrack-<version>-win-x64.zip`, `dotrack-<version>-win-arm64.zip` |
| macOS Apple Silicon / Intel | `dotrack-<version>-osx-arm64.tar.gz`, `dotrack-<version>-osx-x64.tar.gz` |
| Linux x64 / ARM64 | `dotrack-<version>-linux-x64.tar.gz`, `dotrack-<version>-linux-arm64.tar.gz` |

Extract `dotrack` (`dotrack.exe` on Windows) into a permanent directory and add that directory to your `PATH`.

## Verify Installation

```bash
dotrack version
dotrack --help
```

`dotrack version` prints the current Dotrack version and runtime framework; append `--output json` for machine-readable output.

## Upgrade & Uninstall

### Upgrade

- **Installed via installer script**: Re-run the installer script to update to the latest release; if already up to date, the script skips downloading (pass `--force` on Linux/macOS or `$env:DOTRACK_FORCE = '1'` on Windows to force overwrite).
- **Installed via `dotnet tool`**: Run `dotnet tool update -g Dotrack.Host`.
- **Installed from an archive**: Download the newer archive for your platform and replace the existing `dotrack(.exe)` binary.

Upgrading Dotrack preserves all installed plugins and local configuration.

### Uninstall

- **Installed via `dotnet tool`**: Run `dotnet tool uninstall -g Dotrack.Host`.
- **Installed via installer script or archive**: Delete the binary (default script paths: `~/.local/bin/dotrack` on Linux/macOS, `%LOCALAPPDATA%/Programs/Dotrack/bin/dotrack.exe` on Windows).
- To remove local configuration and plugins as well, run `dotrack config path` first to locate the directories, then delete them as needed.

## Where Data & Configuration Are Stored

By default, Dotrack follows each OS's standard directory layout for config, plugin data, and cache:

| Platform | Config Directory | Data & Plugins Directory | Cache Directory |
| --- | --- | --- | --- |
| Windows | `%LOCALAPPDATA%/dotrack/config` | `%LOCALAPPDATA%/dotrack/data` | `%LOCALAPPDATA%/dotrack/cache` |
| macOS | `~/Library/Application Support/dotrack/config` | `~/Library/Application Support/dotrack/data` | `~/Library/Caches/dotrack` |
| Linux | `~/.config/dotrack` | `~/.local/share/dotrack` | `~/.cache/dotrack` |

On Linux, `XDG_CONFIG_HOME`, `XDG_DATA_HOME`, and `XDG_CACHE_HOME` are respected automatically when set.

Run the following command at any time to inspect the active paths on your machine:

```bash
dotrack config path
```

### Custom Home Directory (`DOTRACK_HOME`)

To consolidate all Dotrack files under a single directory (for example, a container volume, portable workspace, or isolated environment), set `DOTRACK_HOME`:

```bash
# Linux / macOS
export DOTRACK_HOME=/data/dotrack
dotrack config path
```

```powershell
# Windows (PowerShell)
$env:DOTRACK_HOME = 'D:/data/dotrack'
dotrack config path
```

When set, config, data, and cache consolidate under `<DOTRACK_HOME>/config`, `<DOTRACK_HOME>/data`, and `<DOTRACK_HOME>/cache`.

---

Next: [Configuration & Troubleshooting](config-and-troubleshooting.md) | [Managing Plugins](../plugins/manage-plugins.md) | [Back to Overview](../../README.md)
