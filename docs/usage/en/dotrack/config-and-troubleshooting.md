English | [简体中文](../../zh-CN/dotrack/配置与排障.md)

# Configuration & Troubleshooting

This guide explains how to manage multiple configuration profiles, enable shell autocompletion, and diagnose or recover from environment and plugin issues with `doctor`.

## Multiple Configuration Profiles

Dotrack supports isolated profiles for different environments (defaulting to `default`; create `staging`, `prod`, etc. as needed). Plugin settings are also isolated per profile.

### Reading, Writing & Switching Profiles

By default, config commands read and write the active profile; add `--base` to target the shared base configuration in `config.json`.

```bash
# Set single or batch configuration keys ("<key> <value>" or "<key>=<value>")
dotrack config set api:url https://api.staging.example --profile staging
dotrack config set api:timeout=30 api:retry=3 --profile staging

# Write to base config (applies across all profiles)
dotrack config set logging:level Warning --base

# Persist the default active profile (used whenever --profile is omitted)
dotrack config set activeProfile staging --base

# Inspect a single key or all keys (use --show-source to see which layer won)
dotrack config get api:url --profile staging --show-source
dotrack config list --profile staging --show-source

# Remove a single key or reset an entire profile
dotrack config unset api:timeout --profile staging
dotrack config reset --profile staging --yes
```

`--show-source` reports whether each value came from defaults, base config, a profile, or an environment variable. Plugins typically namespace their keys with their own prefix (for example, `mirror:relayUrl`).

### Sensitive Value Masking

Keys whose names contain `token`, `password`, `secret`, `apikey`, `connectionstring`, `privatekey`, `credential`, or `pat` are automatically masked as `********` in `config get` and `config list`. Pass `--reveal` when you explicitly need to inspect the raw value:

```bash
dotrack config get auth:token --profile staging --reveal
```

### Configuration Precedence

When the same key is defined in multiple places, later layers override earlier ones:

1. Built-in defaults
2. Base configuration (`config.json`)
3. Active profile configuration (`profiles/<profile>.json`)
4. Environment variables (`DOTRACK_` prefix; replace `:` in key names with `__`, e.g., `DOTRACK_API__TIMEOUT=60`)
5. Explicit options passed on the current CLI invocation

### Adjusting Diagnostic Log Verbosity

By default, Dotrack writes only `Warning` and higher logs to `stderr`, keeping normal output (including `--output json`) clean. Increase verbosity temporarily when troubleshooting:

```bash
# Enable verbose diagnostic logs for one run
dotrack --verbose <command>

# Or set a specific level via environment variable (Trace / Debug / Information / Warning / Error / Critical / None)
DOTRACK_LOGGING__LEVEL=Information dotrack <command>
```

## Shell Autocompletion

With autocompletion enabled, pressing `Tab` completes `dotrack` commands, subcommands, and installed plugins' top-level commands.

### Bash

Append to `~/.bashrc` and reload with `source ~/.bashrc`:

```bash
eval "$(dotrack completion bash)"
```

### Zsh

Append to `~/.zshrc` and reload with `source ~/.zshrc`:

```bash
eval "$(dotrack completion zsh)"
```

### PowerShell

Add to your PowerShell `$PROFILE` and open a new terminal:

```powershell
dotrack completion powershell | Out-String | Invoke-Expression
```

## Diagnostics & Emergency Recovery

### Run `dotrack doctor`

When commands are missing, plugins fail to load, or private feeds cannot be reached, run `doctor` first:

```bash
# Full diagnostics (includes network source probes; default 15s timeout per source)
dotrack doctor

# Skip network probes in offline environments
dotrack doctor --skip-network

# JSON output for automation (--strict treats warnings as non-zero failures)
dotrack doctor --skip-network --strict --output json
```

`doctor` checks directory permissions, configuration JSON syntax, configured source reachability and authentication, installed plugin integrity, and command-index consistency, pinpointing any failing checks.

### Recovering from a Broken Plugin

Pass `--no-plugin` (or set `DOTRACK_NO_PLUGIN=1`) to bypass all plugins completely so you can list and uninstall the offending plugin:

```bash
dotrack --no-plugin plugin list
dotrack --no-plugin plugin uninstall <broken-plugin-id>
dotrack --no-plugin doctor --skip-network
```

Under normal operation, corrupted or incompatible plugins are isolated automatically, shown as `[degraded]` with a reason in `dotrack plugin list`, without affecting built-in commands or other healthy plugins.

## Common Exit Codes

When scripting `dotrack` built-in commands, inspect the process exit code:

| Exit Code | Meaning |
| --- | --- |
| `0` | Success |
| `1` | Runtime error (network failure, plugin operation failure, etc.) |
| `2` | Invalid arguments or usage error |
| `130` | Interrupted by user (`Ctrl+C`) |

When invoking a business plugin command, the exit code is determined by that plugin (for example, forwarding a remote or child process exit code); refer to the plugin's documentation when scripting against it.

---

Previous: [Install & Upgrade](install-and-upgrade.md) | Next: [Managing Plugins](../plugins/manage-plugins.md) | [Back to Overview](../../README.md)
