[English](README.md) | 简体中文

# Dotrack 白标宿主示例（`acme`）

演示嵌入 `Dotrack.Core` 与 `Dotrack.Plugins` 构建自定义品牌 CLI（`AcmeCli` / `acme` / `ACME_`），内置 `version`、`config`、`completion`、`plugin`、`source`、`doctor` 与基于 `AssemblyLoadContext` 的隔离插件加载能力。

## 构建与运行

```bash
dotnet build samples/WhiteLabelHost/WhiteLabelHost.csproj -c Release

# 使用隔离的 ACME_HOME 运行
ACME_HOME=/tmp/acme-demo dotnet run --project samples/WhiteLabelHost/WhiteLabelHost.csproj -f net10.0 -- version --output json
ACME_HOME=/tmp/acme-demo dotnet run --project samples/WhiteLabelHost/WhiteLabelHost.csproj -f net10.0 -- completion bash
```

## 安装并运行 `MinimalPlugin`

```bash
ACME_HOME=/tmp/acme-demo dotnet run --project samples/WhiteLabelHost/WhiteLabelHost.csproj -f net10.0 -- \
  plugin install ./artifacts/plugins/Dotrack.Samples.MinimalPlugin.1.0.0.nupkg

ACME_HOME=/tmp/acme-demo dotnet run --project samples/WhiteLabelHost/WhiteLabelHost.csproj -f net10.0 -- \
  greet Acme --output json
```
