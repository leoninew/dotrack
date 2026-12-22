[English](README.md) | 简体中文

# Dotrack 最小插件示例

演示一个最小双目标（`net8.0;net10.0`）Dotrack 插件，覆盖声明式命令、依赖注入、分层配置读取、`--output text|json` 输出以及 `Dotrack.Sdk` 自动打包。

## 构建与打包（从 NuGet.org 还原）

```bash
# 当 Dotrack.Sdk 已发布到 NuGet.org（或通过 samples/Dotrack.Samples.sln 构建）时：
dotnet pack samples/MinimalPlugin/MinimalPlugin.csproj -c Release -o ./artifacts/plugins
```

## 构建与打包（仓内使用本地源）

```bash
# 1. 将 Dotrack 平台包打包到本地目录源
bash scripts/pack-release.sh --skip-tests --output ./artifacts/local-feed

# 2. 使用本地目录源打包示例插件
dotnet pack samples/MinimalPlugin/MinimalPlugin.csproj -c Release -o ./artifacts/plugins \
  -p:RestoreAdditionalProjectSources="$(pwd)/artifacts/local-feed"
```

## 安装与运行

```bash
dotrack plugin install ./artifacts/plugins/Dotrack.Samples.MinimalPlugin.1.0.0.nupkg
dotrack greet Dotrack --times 2 --output json
```
