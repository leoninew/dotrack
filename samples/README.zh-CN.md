[English](README.md) | 简体中文

# Dotrack 示例工程

`samples/Dotrack.Samples.sln` 集中管理 Dotrack 的两个双目标（`net8.0;net10.0`）外部消费者示例，刻意独立于仓库根目录的 `Dotrack.sln`（避免主解决方案打包发行时混入示例包，也避免仓内未先打包 `Dotrack.Sdk` 时阻塞主构建）：

- [MinimalPlugin](MinimalPlugin/README.zh-CN.md)：演示外部插件如何仅引用 `Dotrack.Sdk` 完成声明式命令、DI、分层配置、`text|json` 输出与自动双目标打包。
- [WhiteLabelHost](WhiteLabelHost/README.zh-CN.md)：演示如何嵌入 `Dotrack.Core` 与 `Dotrack.Plugins` 构建自定义品牌 CLI（`AcmeCli` / `acme` / `ACME_`）。

> `samples/Directory.Build.props` 显式截断了对仓库根目录 `Directory.Build.props` 的继承，确保在 `samples/` 内直接编译与把示例单独复制到外部仓库的行为完全一致。

## 构建方式一：从 NuGet.org 直接还原（`Dotrack.Sdk` 发布后）

`Dotrack.Sdk`（当前 `samples/MinimalPlugin/MinimalPlugin.csproj` 默认为 `0.0.3`）在 NuGet.org 可用后，可直接打开或在命令行构建整个示例解决方案：

```bash
dotnet build samples/Dotrack.Samples.sln -c Release
```

## 构建方式二：使用本仓库本地打包源（离线 / 未发布版本调试）

修改 `src/` 后验证最新本地包时，先将 5 个核心包打到本地目录源，再通过 `-p:RestoreAdditionalProjectSources` 还原并构建：

```bash
# 1. 将 5 个核心包打包到本地目录源
bash scripts/pack-release.sh --skip-tests --output ./artifacts/local-feed

# 2. 使用本地目录源构建示例解决方案
dotnet build samples/Dotrack.Samples.sln -c Release \
  -p:RestoreAdditionalProjectSources="$(pwd)/artifacts/local-feed"

# 3. 单独打包 MinimalPlugin 示例插件
dotnet pack samples/MinimalPlugin/MinimalPlugin.csproj -c Release -o ./artifacts/plugins \
  -p:RestoreAdditionalProjectSources="$(pwd)/artifacts/local-feed"
```
