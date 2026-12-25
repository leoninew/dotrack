English | [简体中文](private-sources-and-ops.zh-CN.md)

# Dotrack Private Sources, Configuration & Operations Guide

This guide targets operations teams and end users, covering private NuGet feed management, the 5-level cross-platform credential chain, atomic plugin install/upgrade/rollback, 5-layer multi-profile configuration with redaction, shell autocompletion, white-label host embedding, and `doctor` diagnostics.

## 1. NuGet Source Management (`dotrack source`)

Dotrack maintains an isolated list of managed feeds in `<ConfigDir>/sources.json`. On first run, it seeds only the public `nuget.org` feed (`https://api.nuget.org/v3/index.json`), which can be disabled or removed at any time (and will not be re-seeded once removed).

```bash
# List configured sources (never prints plaintext credentials; pass --nuget-config to include opt-in feeds)
dotrack source list
dotrack source list --output json

# Add a public/private HTTP V3/V2 feed or a local directory source
dotrack source add corp-feed https://pkgs.corp.example/v3/index.json \
  --auth basic \
  --username ci-bot \
  --secret-ref env:CORP_NUGET_PAT

dotrack source add local-feed ./artifacts/plugin-feed

# Enable, disable, or remove a source (remove also deletes any stored credential for that source)
dotrack source disable nuget.org
dotrack source enable corp-feed
dotrack source remove corp-feed
```

Key `source add` options:

- `--auth <none|basic|apikey|bearer>`: Authentication mode
- `--username <name>`: Basic / PAT username (non-sensitive)
- `--secret-ref env:<VAR>`: Store only an environment variable reference in `sources.json` (never raw passwords)
- `--api-key-header <header>`: Custom API Key header name (default `X-NuGet-ApiKey`)
- `--password-stdin` / `--password-env <VAR>`: Read secret securely and persist to the local `ICredentialStore`
- `--store-password-in-clear-text`: Explicit opt-in for headless environments without a desktop keyring to write POSIX `0600` `<ConfigDir>/credentials.json`
- `--protocol <2|3>`: NuGet protocol version (default `3`; local directory feeds automatically support both flat V2 and hierarchical V3 layouts)

## 2. 5-Level Cross-Platform Credential Resolution Chain

When running authenticated `plugin install`, `plugin upgrade`, or `doctor` commands, credentials resolve in strict priority order (highest → lowest):

1. **Command-Level Secure Input**: `--password-stdin` or `--password-env <VAR>`
2. **Convention Environment Variables**: `<PREFIX>SOURCE_<NORMALIZED_NAME>_USERNAME` / `_PASSWORD` / `_TOKEN` / `_API_KEY` / `_API_KEY_HEADER` (source name uppercased with non-`[A-Z0-9]` replaced by `_`, e.g., `corp-feed` → `DOTRACK_SOURCE_CORP_FEED_PASSWORD`), plus compatibility with standard NuGet `NuGetPackageSourceCredentials_<Name>`
3. **`sources.json` Reference**: `secretRef: "env:<VAR>"`
4. **Local Credential Store (`ICredentialStore`)**:
   - Windows: DPAPI (`CurrentUser`) encrypted in `<ConfigDir>/credentials.json`
   - macOS / Linux: System keyring; headless/CI environments refuse silent plaintext writes by default and prompt to use `env:`, writing a `0600` file only with explicit `--store-password-in-clear-text` (and emitting a `chmod 600` warning to `stderr` if overly broad permissions are detected on read)
5. **Opt-In `nuget.config` Compatibility (Off by Default)**: Enabled only via `--nuget-config <path>`, `DOTRACK_NUGET_CONFIG`, or `plugins:useNuGetConfig=true`, supporting `%ENV%` expansion and `NuGetPackageSourceCredentials_<Name>`

### Common Private NuGet Feed Examples

```bash
# GitHub Packages (Basic / PAT)
export DOTRACK_SOURCE_GITHUB_USERNAME="your-github-user"
export DOTRACK_SOURCE_GITHUB_PASSWORD="ghp_your_token"
dotrack source add github https://nuget.pkg.github.com/YOUR_ORG/index.json --auth basic

# Nexus / Artifactory / Azure Artifacts (API Key or Bearer Token)
dotrack source add nexus https://nexus.corp.example/repository/nuget-group/index.json \
  --auth apikey \
  --api-key-header X-NuGet-ApiKey \
  --secret-ref env:NEXUS_API_KEY

dotrack source add internal-bearer https://feed.corp.example/v3/index.json \
  --auth bearer \
  --secret-ref env:CORP_BEARER_TOKEN

# BaGet / Local Directory Source
dotrack source add baget http://127.0.0.1:5555/v3/index.json
dotrack source add offline-dir /srv/dotrack-plugins
```

> Security boundary: `sources.json` never stores plaintext secrets, and no CLI output, JSON report, or `401`/`403` error ever echoes passwords, tokens, API keys, or Base64 Basic auth payloads. Plugin secrets persisted through `ISecretStore` live separately in `<ConfigDir>/secrets/<scope>.json`, strictly isolated from host NuGet `<ConfigDir>/credentials.json` (following the same Windows DPAPI / injectable keyring / headless no-silent-plaintext / explicit atomic POSIX `0600` + overly-permissive `stderr` warning semantics).

## 3. Plugin Install, Upgrade, Rollback & Uninstall

```bash
# Install by Package ID from configured sources (latest stable by default)
dotrack plugin install Acme.HelloPlugin
dotrack plugin install Acme.HelloPlugin --version 1.0.0 --source corp-feed
dotrack plugin install Acme.HelloPlugin --prerelease --no-cache

# Install from an offline .nupkg file
dotrack plugin install ./Acme.HelloPlugin.1.0.0.nupkg

# Upgrade a single plugin or all installed plugins (--all skips plugin link directories)
dotrack plugin upgrade Acme.HelloPlugin --no-cache
dotrack plugin upgrade --all --output json

# Inspect, enable/disable, and uninstall (uninstall also cleans old version directories and download cache)
dotrack plugin list --output json
dotrack plugin info Acme.HelloPlugin
dotrack plugin disable Acme.HelloPlugin
dotrack plugin enable Acme.HelloPlugin
dotrack plugin uninstall Acme.HelloPlugin
```

Atomicity and rollback: downloaded packages unpack into a temporary staging directory where Manifest Schema v1, `hostApiVersion`, target framework (`net8.0`/`net10.0`), SHA-256 checksums, and top-level command conflicts are validated before atomically swapping the version directory and updating `plugins.json` and `command-index.json`. Any failure rolls back automatically and leaves the previous version intact.

## 4. 5-Layer Multi-Profile Configuration & Sensitive Redaction

### 4.1 Directory Layout

When `DOTRACK_HOME` (or a white-label `<PREFIX>HOME`) is set, all directories consolidate underneath it:

- Config: `<HOME>/config` (`config.json`, `profiles/<profile>.json`, `sources.json`, `credentials.json`, and scoped plugin secrets `secrets/<scope>.json`)
- Data & Plugins: `<HOME>/data` (`plugins.json`, `command-index.json`, `plugins/<id>/<version>/`)
- Cache: `<HOME>/cache` (`staging/`, `downloads/`)

When `DOTRACK_HOME` is unset, Dotrack follows platform standards (Windows `%LOCALAPPDATA%/dotrack`, macOS `~/Library/Application Support/dotrack` + `~/Library/Caches/dotrack`, Linux XDG directories).

### 4.2 Merge Priority (Lowest → Highest) & Common Commands

`Defaults` → `Base Config (config.json)` → `Active Profile (profiles/<profile>.json)` → `Environment (DOTRACK_*, __ maps to :)` → `CLI Global Options`

```bash
# Read and write config (targets active profile by default; add --base for shared config.json)
dotrack config set api:url https://api.staging.example --profile staging
dotrack config set auth:token=my-secret-value api:timeout=30 --profile staging

# Inspect config (sensitive keys token/password/secret/apikey/connectionstring/privatekey/credential/pat mask to ******** by default)
dotrack config get auth:token --profile staging
dotrack config get auth:token --profile staging --reveal
dotrack config list --profile staging --show-source
dotrack config list --profile staging --format env --reveal

# Inspect paths, unset keys, and reset profile
dotrack config path --output json
dotrack config unset api:timeout --profile staging
dotrack config reset --profile staging --yes

# Control minimum stderr log level (default Warning; Trace/Debug/Information/Warning/Error/Critical/None)
dotrack config set logging:level Information
DOTRACK_LOGGING__LEVEL=Information dotrack <command> --output json
```

> Log level notes: `logging:level` (and `DOTRACK_LOGGING__LEVEL`) controls diagnostic logs written to `stderr` only (flushed immediately per line) and never contaminates `--output json` on `stdout`. Invalid values fail with exit code `2` (`doctor` falls back tolerantly to `Warning`). Passing `--verbose` guarantees the minimum level is at most `Debug` without downgrading an explicit `Trace`.

## 5. Shell Autocompletion (PowerShell / Bash / Zsh)

Autocompletion operates strictly on the built-in command tree and Stage 1 `command-index.json` placeholders with **zero business plugin ALC loading**:

```bash
# Bash (append to ~/.bashrc)
eval "$(dotrack completion bash)"

# Zsh (append to ~/.zshrc)
eval "$(dotrack completion zsh)"

# PowerShell (add to your PowerShell $PROFILE)
# dotrack completion powershell | Out-String | Invoke-Expression
```

## 6. `doctor` Diagnostics & `--no-plugin` Emergency Recovery

`dotrack doctor` loads zero business plugin ALCs and still produces structured `text`/`json` diagnostic reports even when `config.json` or `command-index.json` is corrupted:

```bash
# Full diagnostics (includes HTTP source probes, default 15s timeout)
dotrack doctor --timeout 15

# Offline/CI mode skipping network probes, outputting JSON
dotrack doctor --skip-network --output json

# Strict mode (warnings such as POSIX 0644 credential permissions also return exit code 1)
dotrack doctor --skip-network --strict
```

Diagnostic checks cover:

1. **Environment & Paths**: Read/write access across all 5 path categories + POSIX `0600` permission check on `credentials.json`
2. **Configuration Validity**: JSON syntax for `config.json` and the active profile, plus `activeProfile` validity
3. **Source Connectivity & Auth**: Zero-plaintext verification for `sources.json`, local directory readability, HTTP(S) feed reachability, and zero-leak `401`/`403` diagnostics
4. **Plugin Integrity & Degradation Summary**: Directories, manifests, `hostApiVersion`, TFM compatibility, SHA-256 verification, and `degraded` plugin summary
5. **Command Index Consistency**: Missing, drifted, or orphaned routes and command collisions in `command-index.json`

If a broken plugin enters `degraded` state, the host and all healthy plugins remain unaffected. You can also bypass the plugin subsystem completely with `--no-plugin` (or `DOTRACK_NO_PLUGIN=1`) during recovery:

```bash
dotrack --no-plugin plugin list
dotrack --no-plugin plugin uninstall Broken.PluginId
dotrack --no-plugin doctor --skip-network
```

## 7. White-Label Host Embedding

External teams can reference `Dotrack.Core` and `Dotrack.Plugins` (`0.0.4` / `HostApiVersion 0.2`) directly and customize application name, command name, and environment variable prefix (e.g., `AcmeCli` / `acme` / `ACME_`) via `DotrackHostBuilder`—injecting `UseStandardInput`, `UseStandardStreams`, `UseSecretStore`, and other extension points while reusing the complete configuration, source management, plugin runtime, `doctor`, and shell completion stack. See the runnable sample in [samples/WhiteLabelHost](../samples/WhiteLabelHost/README.md).
