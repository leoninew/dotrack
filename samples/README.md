English | [简体中文](README.zh-CN.md)

# Dotrack Samples

`samples/Dotrack.Samples.sln` groups two dual-target (`net8.0;net10.0`) external-consumer samples for Dotrack. It is intentionally kept separate from the root `Dotrack.sln` so sample packages are never mixed into platform releases and root builds are not blocked before `Dotrack.Sdk` is packed locally:

- [MinimalPlugin](MinimalPlugin/README.md): demonstrates an external plugin referencing only `Dotrack.Sdk` with declarative commands, DI, layered configuration, `text|json` output, and automatic dual-target packaging.
- [WhiteLabelHost](WhiteLabelHost/README.md): demonstrates embedding `Dotrack.Core` and `Dotrack.Plugins` to build a custom-branded CLI (`AcmeCli` / `acme` / `ACME_`).

> `samples/Directory.Build.props` explicitly stops inheritance from the repository root `Directory.Build.props`, ensuring building inside `samples/` behaves identically to copying a sample into a standalone external repository.

## Option 1: Restore Directly from NuGet.org (Once `Dotrack.Sdk` Is Published)

Once `Dotrack.Sdk` (currently defaulting to `0.0.4` in `samples/MinimalPlugin/MinimalPlugin.csproj`) is available on NuGet.org, open or build the sample solution directly:

```bash
dotnet build samples/Dotrack.Samples.sln -c Release
```

## Option 2: Build Against a Local Package Feed (Offline / Unreleased Development)

When validating local changes under `src/`, pack the 5 core packages into a local directory feed first and pass `-p:RestoreAdditionalProjectSources`:

```bash
# 1. Pack the 5 core packages into a local directory feed
bash scripts/pack-release.sh --skip-tests --output ./artifacts/local-feed

# 2. Build the sample solution against the local feed
dotnet build samples/Dotrack.Samples.sln -c Release \
  -p:RestoreAdditionalProjectSources="$(pwd)/artifacts/local-feed"

# 3. Pack the MinimalPlugin sample individually
dotnet pack samples/MinimalPlugin/MinimalPlugin.csproj -c Release -o ./artifacts/plugins \
  -p:RestoreAdditionalProjectSources="$(pwd)/artifacts/local-feed"
```
