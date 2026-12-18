# Task / 子任务 T09：m3-nuget-protocol-lifecycle

最后修改时间: 2026-12-16 12:05:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T09`、方案修订 `r1`
- 交付与验收：基于 `NuGet.Protocol` 原生实现远程与本地目录源插件搜索、SemVer2（含 prerelease）解析、下载、校验和核对及原子化 `plugin install/upgrade/uninstall` 与失败回滚，并通过本地目录源与 BaGet 本地私有源 E2E 集成测试；覆盖意图验收编号 `A10`
- 工作范围与直接依赖：
  - 可写范围：`src/Dotrack.Plugins/NuGet/**`、`src/Dotrack.Plugins/Installation/**`、`src/Dotrack.Plugins/Commands/Plugin*`、`src/Dotrack.Host/DotrackApplication.cs`、`tests/Dotrack.Plugins.Tests/NuGet/**`
  - 直接依赖：`T08` 已审查接受（依赖源管理、5 级跨平台凭据解析与 `AuthenticatedSourceRepositoryFactory`）
- 技术方案与检查：
  1. 封装 `NuGet.Protocol` 客户端（`FindPackageByIdResource` / `PackageMetadataResource` / `SourceCacheContext`）：支持按指定源或全部启用源解析、完整 `NuGetVersion` SemVer2 比较、`--version` 精确版本与 `--prerelease` 开关、缓存控制（`--no-cache` 防 `NU1102` 陈旧缓存干扰）。
  2. 扩展 `plugin install <id>` 与 `plugin upgrade <id>|--all` 复用 `T07` 原子安装事务：下载至 `<CacheDirectory>` → 解压 staging → 校验 Manifest / `hostApiVersion` / SHA-256 / 顶层命令冲突 → 原子切换激活版本并更新 `plugins.json` 与 `command-index.json`；任何中断或校验失败自动回滚并保留旧版本可用。
  3. 完善 `plugin uninstall` 清理旧版本目录与孤儿缓存。
  4. 编写自动化集成测试：覆盖本地目录源及本地私有 NuGet 服务（如 BaGet 容器或内存/轻量 HTTP NuGet V3 模拟服务与 BaGet 端到端用例），验证认证失败明确报错、prerelease 安装、版本升级与中断/篡改回滚。
  5. 检查入口：`dotnet test Dotrack.sln`（双目标全绿，含私有源集成测试）。
  6. 风险：需确保认证 401/403 报错清晰可诊断，且绝不在错误日志与异常堆栈中泄露明文凭据。

## Handoff and reception / 交接与接收

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A09-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#13`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#28`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基于已验收 `T08` 工作区快照，含主责对 `CrossPlatformCredentialStore`/`DotrackApplication`/`SourceAddCommand` 3 处边界微调；勿执行 `git commit`/`push`，勿改 `Dotrack.Abstractions` 及主责既有文档，仅更新本任务文档接收与交付章节）
- 回报位置与渠道：开工前将频道任务 `#13` 置 `in_progress` 并更新本节接收记录，完成后更新下方进展/交付章节并通过 Conflua `message_publish` 回报 `@产品`
- 接收记录：2026-12-16 11:52 `开发（0SHWFCJ4W02S4）` 已接收任务 `T09`（频道 `#13`，分配编号 `A09-01`），基于已验收 `T08` 工作区快照核对原生 `NuGet.Protocol` 客户端、`plugin install/upgrade/uninstall` 原子事务与回滚以及本地目录源 + loopback HTTP NuGet V3 私有源集成测试要求，已将频道任务 `#13` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成（无阻塞，工作区保持未提交状态供主责审查真实 diff）
- 交付：
  - 原生 `NuGet.Protocol` 客户端与远程生命周期编排（`src/Dotrack.Plugins/NuGet/`）：
    - `NuGetPluginModels.cs`：`NuGetPluginQueryOptions`、`ResolvedNuGetPluginPackage`、`DownloadedNuGetPluginPackage`、`PluginUpgradeStatus`、`PluginUpgradeItemResult`、`PluginUpgradeBatchResult`
    - `NuGetPluginClient.cs`：直接复用 `T08` 的 `PluginSourceStore`、`NuGetConfigSourceReader` 与 `AuthenticatedSourceRepositoryFactory`（零 `Process.Start("dotnet", ...)`，继续严守零引用 `Dotrack.Core`/`Host`/`Sdk`/`System.CommandLine`）；基于 `FindPackageByIdResource` 与 `SourceCacheContext` 支持 `--source <name-or-url-or-dir>` / 全部已启用源 / opt-in `--nuget-config` 解析与下载；完整 `NuGetVersion` SemVer2 比较（默认仅最新稳定版、`--prerelease` 包含预发布、`--version` 精确锁定）；`--no-cache` 强制 `NoCache=true` + `DirectDownload=true` + `RefreshMemoryCache=true`；本地目录源自动归一化 `ProtocolVersion=2` 以兼容扁平 V2 与分层 V3 目录源；HTTP `401`/`403` 优先信任 `HttpRequestException.StatusCode` 返回含源名、URL、状态码与凭据指引的清晰报错并对所有凭据/Base64 Basic 载荷执行严格脱敏
    - `RemotePluginManager.cs`：统一编排本地 `.nupkg` 与远程 NuGet Package ID 下载至 `<CacheDir>/downloads/` 并复用 `LocalPluginManager.InstallFromPackage(..., sourceLabel: resolvedSourceName)` 原子预检/替换/回滚管线（`finally` 清理临时 `.nupkg`）；支持单插件与 `--all` 升级（已最新返回 `up-to-date`，`--all` 跳过 `Linked` 插件，失败完整保留旧版本）
  - 卸载清理增强（`src/Dotrack.Plugins/Installation/`）：
    - `PluginOperationModels.cs`、`LocalPluginManager.cs`：`Uninstall` 除删除当前安装目录外，额外清理 `<DataDir>/plugins/<id>/` 残留历史版本目录（空父目录一并移除）及 `<CacheDir>/downloads/<id>.*` 孤儿下载缓存，并在 `PluginUninstallResult` 暴露 `CleanedHistoricalDirectories` 与 `CleanedCacheFiles`
  - 内置 `plugin` 命令与宿主无条件挂接：
    - `src/Dotrack.Plugins/Commands/PluginCommandSecretHelper.cs`、`PluginInstallCommand.cs`、`PluginUpgradeCommand.cs`、`PluginUninstallCommand.cs`：全面支持 `--version`、`--prerelease`、`--source`、`--no-cache`、`--nuget-config`、`--password-stdin`、`--password-env`、`--interactive`、`--force` 与 `--output text|json`
    - `src/Dotrack.Host/DotrackApplication.cs`：无条件注册 `NuGetPluginClient`、`RemotePluginManager` 与 `PluginUpgradeCommand`（确保 `--no-plugin` 下可用）
  - 双目标集成测试（`tests/Dotrack.Plugins.Tests/NuGet/`）：
    - `NuGetPluginFeedFixture.cs`（隔离临时目录打包多版本 `1.0.0`/`1.1.0`/`1.2.0-beta.1` 与篡改版 `2.0.0`，`tests/TestPlugins/` 零 `bin`/`obj` 残留）
    - `LoopbackNuGetV3Server.cs`（基于 `TcpListener` 监听 `127.0.0.1` 临时端口的标准 NuGet V3 `index.json` + `PackageBaseAddress/3.0.0` 真实 HTTP 私有源，支持 Basic/PAT、API Key、Bearer 与 `401`/`403`）
    - `NuGetHostTestHarness.cs`、`LocalDirectorySourceLifecycleTests.cs`、`LoopbackPrivateNuGetV3Tests.cs`（8 条端到端集成用例 × `net8.0`/`net10.0`）
- 版本和证据：
  - 基于已验收 `T08` 工作区快照（工作区未提交，供主责审查真实 diff）
- 检查和验收：
  - `dotnet build Dotrack.sln -c Release`：通过，**0 Warning(s) / 0 Error(s)**（全 9 项目 × `net8.0`/`net10.0`）
  - `dotnet test Dotrack.sln -c Release --no-build`：全绿 **356/356**（0 Failed / 0 Skipped）：
    - `Dotrack.Abstractions.Tests`：`net8.0` 57/57、`net10.0` 57/57
    - `Dotrack.Core.Tests`：`net8.0` 60/60、`net10.0` 60/60
    - `Dotrack.Plugins.Tests`：`net8.0` 51/51、`net10.0` 51/51（含新增 `NuGet` 8/8 × 2 及 `PluginRuntimeBoundaryTests`）
    - `Dotrack.Host.Tests`：`net8.0` 10/10、`net10.0` 10/10
  - `tests/TestPlugins/` 残留检查：`bin`/`obj` 目录数 = `0`
- 风险与未完成项：无（loopback HTTP V3 测试零外网/Docker 依赖，双目标 CI 100% 可复现）。
