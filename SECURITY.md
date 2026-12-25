English | [简体中文](SECURITY.zh-CN.md)

# Security Policy

## Supported Versions

Security fixes are provided for the latest minor/patch release on the `develop` branch:

| Version | Supported |
| --- | --- |
| `0.0.4` (latest) | Yes |
| `< 0.0.4` | No |

## Reporting a Vulnerability

Please **do not** report security vulnerabilities through public GitHub Issues, Pull Requests, or Discussions.

Instead, report vulnerabilities privately using **GitHub Private Vulnerability Reporting** (`Security` → `Advisories` → `Report a vulnerability` on `leoninew/dotrack`), or contact the maintainer directly at `leoninewang@outlook.com`.

Please include:
- Affected version (`dotrack version --output json`), OS, and runtime framework (`net8.0` / `net10.0`).
- Minimal reproduction steps or proof-of-concept.
- Potential security impact and any suggested mitigation.

We aim to acknowledge reports within **72 hours** and provide a triage update or fix timeline within **7 days**.

## Security Scope

In-scope areas for `dotrack`:
- Plugin manifest & SHA-256 integrity verification (`dotrack-plugin.json`, `filesHash`, `doctor`).
- Plugin isolation boundaries (`AssemblyLoadContext`, NuGet package extraction path traversal / zip-slip).
- Secret storage (`ISecretStore`: Windows DPAPI, macOS Keychain, Linux Secret Service, and explicit `0600` fallback) and sensitive config/log redaction.
- Installer script integrity (`scripts/install.sh`, `scripts/install.ps1` SHA-256 verification).

Out of scope:
- Malicious code deliberately executed by a user-installed third-party plugin once explicitly installed and enabled (Dotrack provides assembly dependency isolation, not an OS-level sandbox).
