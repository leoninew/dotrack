English | [简体中文](README.zh-CN.md)

# Dotrack White-Label Host Sample (`acme`)

Demonstrates embedding `Dotrack.Core` and `Dotrack.Plugins` to build a custom-branded CLI (`AcmeCli` / `acme` / `ACME_`) with built-in `version`, `config`, `completion`, `plugin`, `source`, `doctor`, and isolated ALC plugin loading.

## Build and Run

```bash
dotnet build samples/WhiteLabelHost/WhiteLabelHost.csproj -c Release

# Run with an isolated ACME_HOME
ACME_HOME=/tmp/acme-demo dotnet run --project samples/WhiteLabelHost/WhiteLabelHost.csproj -f net10.0 -- version --output json
ACME_HOME=/tmp/acme-demo dotnet run --project samples/WhiteLabelHost/WhiteLabelHost.csproj -f net10.0 -- completion bash
```

## Install and Run `MinimalPlugin`

```bash
ACME_HOME=/tmp/acme-demo dotnet run --project samples/WhiteLabelHost/WhiteLabelHost.csproj -f net10.0 -- \
  plugin install ./artifacts/plugins/Dotrack.Samples.MinimalPlugin.1.0.0.nupkg

ACME_HOME=/tmp/acme-demo dotnet run --project samples/WhiteLabelHost/WhiteLabelHost.csproj -f net10.0 -- \
  greet Acme --output json
```
