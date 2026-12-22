English | [简体中文](../../zh-CN/plugins/插件源与认证.md)

# Plugin Sources & Authentication

Dotrack distributes plugins via NuGet feeds. On first run, it enables the public `nuget.org` source automatically. If your team uses an internal feed, artifact repository, or offline folder, manage it with `dotrack source`.

## Listing & Managing Sources

```bash
# List all configured plugin sources (never displays plaintext passwords or tokens)
dotrack source list

# Disable or re-enable a source (e.g., disable nuget.org in air-gapped networks)
dotrack source disable nuget.org
dotrack source enable nuget.org

# Remove a source (also deletes any locally stored credentials for that source)
dotrack source remove corp-feed
```

To change the URL or rotate stored credentials for an existing source, run `dotrack source remove <name>` followed by `dotrack source add`.

## Adding a Local Directory Source

Ideal for offline distribution or local testing—point directly at a directory containing `.nupkg` files:

```bash
dotrack source add local-feed ./artifacts/plugin-feed
dotrack plugin install <plugin-id> --source local-feed
```

## Adding a Private Remote Source & Authentication

Dotrack separates source definitions (`<ConfigDir>/sources.json`) from secrets—plaintext passwords are never written to `sources.json`. Choose the method that fits your environment:

### Option 1: Reference an Environment Variable (Recommended for CI, Servers & Shared Scripts)

Only the environment variable name is saved in config; the actual secret is read at runtime:

```bash
# Basic / Personal Access Token (e.g., GitHub Packages)
export CORP_NUGET_PAT="ghp_your_token"
dotrack source add github https://nuget.pkg.github.com/YOUR_ORG/index.json \
  --auth basic \
  --username your-github-user \
  --secret-ref env:CORP_NUGET_PAT

# API Key (e.g., Nexus / Artifactory; defaults to X-NuGet-ApiKey, override via --api-key-header)
export NEXUS_API_KEY="your_api_key"
dotrack source add nexus https://nexus.corp.example/repository/nuget-group/index.json \
  --auth apikey \
  --secret-ref env:NEXUS_API_KEY

# Bearer Token
export CORP_BEARER_TOKEN="your_bearer_token"
dotrack source add corp-feed https://feed.corp.example/v3/index.json \
  --auth bearer \
  --secret-ref env:CORP_BEARER_TOKEN
```

### Option 2: Store in the Local Secure Credential Store (Best for Developer Workstations)

Pass the secret once via `stdin` or an environment variable so it is encrypted by the OS credential store (Windows DPAPI; macOS / Linux system keyring):

```bash
printf '%s' "$MY_TOKEN" | dotrack source add corp-feed https://feed.corp.example/v3/index.json \
  --auth basic \
  --username alice \
  --password-stdin
```

#### Headless Linux Servers & Containers Without a Keyring

Headless environments refuse to save plaintext credentials silently; prefer Option 1 (`--secret-ref env:<VAR>`). If local file persistence is strictly required, pass `--store-password-in-clear-text` alongside `--password-stdin` or `--password-env` to save credentials in `<ConfigDir>/credentials.json` with owner-only (`0600`) permissions (run `dotrack config path` to see `<ConfigDir>`):

```bash
printf '%s' "$CORP_NUGET_PAT" | dotrack source add corp-feed https://feed.corp.example/v3/index.json \
  --auth basic \
  --username ci-bot \
  --password-stdin \
  --store-password-in-clear-text
```

### One-Off Credentials or Existing `nuget.config`

To authenticate a single install or upgrade without persisting credentials:

```bash
# Read credentials from an environment variable for this command only
dotrack plugin install <plugin-id> --source corp-feed --password-env CORP_NUGET_PAT

# Or pass credentials via stdin
printf '%s' "$CORP_NUGET_PAT" | dotrack plugin install <plugin-id> --source corp-feed --password-stdin

# Opt in to an existing nuget.config (ignored by default)
dotrack plugin install <plugin-id> --nuget-config ./nuget.config
```

## Quick Option Reference (`dotrack source add`)

| Option | Description | Default |
| --- | --- | --- |
| `--auth <none\|basic\|apikey\|bearer>` | Authentication mode | `none` |
| `--username <name>` | Basic / PAT username | None |
| `--secret-ref env:<VAR>` | Store an environment variable reference in `sources.json` | None |
| `--password-stdin` / `--password-env <VAR>` | Read secret securely and save to the local credential store | None |
| `--api-key-header <header>` | Custom API Key HTTP header | `X-NuGet-ApiKey` |
| `--protocol <2\|3>` | NuGet protocol version | `3` |
| `--store-password-in-clear-text` | Allow writing `0600` `credentials.json` when no OS keyring is available | Off |

> If you encounter `401` / `403` authentication errors, run `dotrack doctor` to verify each source's connectivity and credential configuration.

---

Previous: [Managing Plugins](manage-plugins.md) | Next: [Building Your Own Plugin](build-a-plugin.md) | [Back to Overview](../../README.md)
