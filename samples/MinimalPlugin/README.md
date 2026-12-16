# DotRack Minimal Plugin Sample

Demonstrates a minimal dual-target (`net8.0;net10.0`) DotRack plugin with declarative commands, dependency injection, layered configuration lookup, `--output text|json`, and automatic `DotRack.Sdk` packaging.

## Build and Pack (Inside Repo with Local Feed)

```bash
# 1. Pack DotRack platform packages into a local directory feed
dotnet pack DotRack.sln -c Release -o ./artifacts/local-feed

# 2. Pack the sample plugin using that local feed
dotnet pack samples/MinimalPlugin/MinimalPlugin.csproj -c Release -o ./artifacts/plugins \
  -p:RestoreAdditionalProjectSources="$(pwd)/artifacts/local-feed"
```

## Install and Run

```bash
dotrack plugin install ./artifacts/plugins/DotRack.Samples.MinimalPlugin.1.0.0.nupkg
dotrack greet DotRack --times 2 --output json
```
