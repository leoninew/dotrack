English | [简体中文](../../zh-CN/plugins/插件管理.md)

# Managing Plugins

This guide covers installing, inspecting, upgrading, enabling/disabling, and uninstalling Dotrack plugins, as well as linking local build directories during development.

## Installing Plugins

### Online Install from Configured Sources

Dotrack comes preconfigured with the public `nuget.org` source. Install the latest stable version by package ID:

```bash
dotrack plugin install <plugin-id>
```

Common installation options:

```bash
# Install a specific version
dotrack plugin install <plugin-id> --version 1.0.0

# Install from a specific source (source name, feed URL, or local directory path)
dotrack plugin install <plugin-id> --source corp-feed

# Allow prerelease versions and bypass local cache to fetch the latest metadata
dotrack plugin install <plugin-id> --prerelease --no-cache
```

### Offline Install from a Local `.nupkg` File

In air-gapped or private networks, pass a local `.nupkg` file path directly:

```bash
dotrack plugin install ./Acme.SamplePlugin.1.0.0.nupkg
```

If checksum verification fails or a top-level command collides with an existing plugin, Dotrack rolls back automatically without affecting any previously installed version.

## Inspecting Installed Plugins

```bash
# List all plugins, versions, status flags, and exposed commands
dotrack plugin list

# Show detailed metadata and installation path for a single plugin
dotrack plugin info <plugin-id>
```

`plugin list` annotates each plugin's state in square brackets:

| Status Tag | Meaning |
| --- | --- |
| `[enabled]` | Installed via `plugin install` and active |
| `[disabled]` | Installed via `plugin install` and manually disabled |
| `[bundled]` | Read-only plugin shipped inside a bundled archive (ready to use upon extraction) |
| `[linked]` | Local development build directory linked via `plugin link` |
| `[degraded]` | Corrupted or incompatible; isolated and skipped (reason appended at the end of the line) |

### Coexistence Rules: Bundled vs. User-Installed Plugins

When using an archive with bundled plugins and also installing or linking the same plugin ID locally, precedence works as follows:

1. **Locally linked plugins (`[linked]`)** always take highest priority.
2. **Manually disabled user installs (`[disabled]`)** stay disabled and are never re-activated by the bundled copy.
3. When both are enabled: **a strictly newer bundled version takes over** (so upgrading the bundle is never shadowed by an older install); **when versions are equal or the user-installed version is higher, the user install wins**, falling back automatically to the bundled copy if the user install is uninstalled.

## Upgrading Plugins

```bash
# Upgrade a single plugin to the latest stable version
dotrack plugin upgrade <plugin-id>

# Upgrade to a pinned version, or bypass cache
dotrack plugin upgrade <plugin-id> --version 1.2.0
dotrack plugin upgrade <plugin-id> --no-cache

# Upgrade all installed plugins at once (automatically skips locally linked plugins)
dotrack plugin upgrade --all
```

If an upgrade fails at any step, Dotrack rolls back automatically so the previous version remains usable.

## Disabling, Enabling & Uninstalling

```bash
# Temporarily disable a plugin (keeps files on disk; stops handling its commands)
dotrack plugin disable <plugin-id>

# Re-enable a disabled plugin
dotrack plugin enable <plugin-id>

# Uninstall completely (also cleans up old version directories and download cache)
dotrack plugin uninstall <plugin-id>
```

> Read-only `[bundled]` plugins (without a separate user installation) cannot be uninstalled or disabled directly. To override a bundled copy, install the same or a newer version of the same plugin ID; installing a lower version leaves the newer bundled copy active.

## Local Development Linking (`link` / `unlink`)

When developing or modifying a plugin, link its build output directory directly to avoid repacking and reinstalling on every edit:

```bash
# Link a local build output directory containing dotrack-plugin.json
dotrack plugin link ./MyPlugin/bin/Debug/net10.0

# Unlink once done debugging
dotrack plugin unlink <plugin-id>
```

Locally linked plugins appear as `[linked]` in `plugin list`. Rebuild the project and re-run the command to test your changes immediately.

---

Previous: [Configuration & Troubleshooting](../dotrack/config-and-troubleshooting.md) | Next: [Plugin Sources & Authentication](sources-and-auth.md) | [Back to Overview](../../README.md)
