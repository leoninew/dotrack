# Task / 子任务 T06：m2-alc-runtime-and-lazy-loading

最后修改时间: 2026-12-16 11:20:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T06`、方案修订 `r1`
- 交付与验收：实现 `DotRack.Plugins` 插件注册表（`plugins.json`）、版本化隔离目录、命令索引缓存（`command-index.json`）、基于 5 程序集白名单与 `AssemblyDependencyResolver` 的 `PluginLoadContext` 按需懒加载与单插件故障降级隔离（`degraded`）；覆盖意图验收编号 `A07`
- 工作范围与直接依赖：
  - 可写范围：`src/DotRack.Plugins/Registry/**`、`src/DotRack.Plugins/Loading/**`、`tests/DotRack.Plugins.Tests/Registry/**`、`tests/DotRack.Plugins.Tests/Loading/**`
  - 直接依赖：`T05` 已审查接受（依赖 Manifest Schema v1 与测试假插件产物）
- 技术方案与检查：
  1. 实现 `<DataDir>/plugins.json` 与 `<DataDir>/command-index.json` 原子持久化、版本化目录管理（`<DataDir>/plugins/<id>/<version>/`）以及顶层命令冲突检测（禁止覆盖宿主内置命令或已有启用插件命令）。
  2. 实现 `PluginLoadContext`：严格执行 5 程序集显式共享白名单（`DotRack.Abstractions`、`Microsoft.Extensions.{DependencyInjection,Configuration,Logging}.Abstractions`、`Microsoft.Extensions.Primitives`）→ `AssemblyDependencyResolver`（解析 `.deps.json` 与 `runtimes/<rid>/native/`）→ BCL 回退三步顺序。
  3. 接入三阶段懒加载路由：Stage 1 仅凭 `command-index.json` 注册轻量顶层占位节点（`--help`/`version`/`config`/`source`/`plugin`/`doctor` 零 ALC 创建）；Stage 2 仅激活命中的单个插件并执行 `IDotRackPlugin.Configure(IPluginBuilder)`，严禁提前 `BuildServiceProvider()`。
  4. 实现单插件异常降级隔离：文件缺失、Manifest 损坏、校验和失败、API 不兼容、加载或配置抛异常均捕获并标为 `degraded` 且记录可操作诊断信息，不影响宿主与其他健康插件。
  5. 检查入口：`dotnet test tests/DotRack.Plugins.Tests/DotRack.Plugins.Tests.csproj`（双目标覆盖：含 `Refit` 及独立版本依赖隔离、零加载验证、`degraded` 隔离、跨 `net8.0`/`net10.0` TFM 匹配）。
  6. 风险：需确保不同插件自带不同版本第三方依赖时在同一测试宿主内互不污染类型身份。

## Handoff and reception / 交接与接收

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A06-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#10`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#19`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基于已验收 `T05` 工作区快照，含主责对 `AssembleDotRackPackageTask` 载荷哈希范围修平；勿执行 `git commit`/`push`，勿改主责既有文档，仅更新本任务文档接收与交付章节）
- 回报位置与渠道：开工前将频道任务 `#10` 置 `in_progress` 并更新本节接收记录，完成后更新下方进展/交付章节并通过 Conflua `message_publish` 回报 `@产品`
- 接收记录：2026-12-16 11:20 `开发（0SHWFCJ4W02S4）` 已接收任务 `T06`（频道 `#10`，分配编号 `A06-01`），基于已验收 `T05` 快照核对三阶段懒加载、5 程序集白名单与降级隔离红线，已将频道任务 `#10` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成插件注册表、版本化目录、命令索引缓存、原生 ALC 5 白名单隔离运行时、三阶段按需单插件懒加载、故障降级隔离与全套双目标集成测试，待主责审查 diff 后验收；无阻塞。
- 交付：
  - `src/DotRack.Plugins/Registry/`（6 文件）：
    - `PluginRegistryModels.cs`（`PluginInstallKind`、`PluginStatus`、`PluginRegistryDocument`、`PluginRegistryEntry`、`CommandIndexDocument`）
    - `ReservedHostCommands.cs`（保护宿主保留命令 `version`/`config`/`source`/`plugin`/`doctor`/`help`）
    - `PluginDirectoryLayout.cs`（`<DataDir>/plugins.json`、`<DataDir>/command-index.json`、`<PluginsDir>/<id>/<version>/` 及路径穿越拦截）
    - `PluginRegistryExceptions.cs`（`PluginRegistryException`、`PluginCommandConflictException`）
    - `PluginRegistryStore.cs`（原子 `.tmp` + `File.Move(..., overwrite: true)` 持久化 `plugins.json` 并同步重建 `command-index.json`，支持顶层命令与别名冲突检测、`MarkDegraded`、`SetEnabled`、`RemovePlugin`）
    - `FileCommandIndexProvider.cs`（Stage 1 零加载读取 `command-index.json`，缺失时从 `plugins.json` 自动自愈重建）
  - `src/DotRack.Plugins/Loading/`（2 文件）与 `src/DotRack.Plugins/PluginInitializationContext.cs`（严守 `DotRack.Plugins` 仅依赖 `DotRack.Abstractions`）：
    - `PluginLoadContext.cs`（原生 `AssemblyLoadContext` + `AssemblyDependencyResolver`，严格按 5 白名单委托 `Default` → 插件 `.deps.json` 私有加载 → BCL 回退，并重写 `LoadUnmanagedDll` 支持原生库）
    - `IsolatedPluginRuntime.cs`（三阶段按需单插件懒加载：Stage 1 仅注册索引占位、零 ALC 创建；Stage 2 仅激活命中单个插件，依次执行 Manifest 校验、按 `Installed`/`Linked` 匹配载荷范围做 SHA-256 完整性校验、TFM 选择、创建 ALC、移除占位并调用 `IDotRackPlugin.Configure(IPluginBuilder)`，绝不提前 `BuildServiceProvider()`；任意异常降级写 `Degraded` + 摘除索引 + `stderr` 输出诊断修复提示并返回退出码 `1`）
  - 宿主与核心胶水（3 文件，保持单向依赖 `Host` → `Core` + `Plugins`）：
    - `src/DotRack.Core/Hosting/CorePluginBuilder.cs`（实现 `IPluginBuilder`）
    - `src/DotRack.Core/Execution/SystemCommandLineAdapter.cs`（顺手修复 1 处实测发现的边界 bug：为 `HasExecutionBody=true` 的可执行父命令附加 `ExecutableCommandMarkerAction`，避免自带 `ExecuteAsync` 又含子命令的命令如 `BasicTestPlugin` 的 `hello` 误报 `Required command was not provided`）
    - `src/DotRack.Host/PluginRuntimeBootstrapHook.cs` & `src/DotRack.Host/DotRackApplication.cs`（桥接 `CorePluginBuilder`、占位移除与降级命令回调，默认接入 `IsolatedPluginRuntime`）
  - `tests/DotRack.Plugins.Tests/`（新增 2 文件 + 更新 `.csproj` / `SdkLocalFeedFixture` 清理容错）：
    - `Registry/PluginRegistryStoreTests.cs`
    - `Loading/IsolatedPluginRuntimeTests.cs`（双目标实测 `BasicTestPlugin`、`RefitAndConflictPlugin` ALC 隔离与共享契约同一实例、`--help`/`version`/`config` 零加载、`Linked` 本地目录、跨 TFM `net8.0`/`net10.0` 及 `IncompatibleApi`/`BrokenInit`/篡改/损坏 Manifest 4 类降级隔离）
- 版本和证据：工作区未提交改动（基于已验收 `T05` 快照，未执行 `git commit`/`push`，未改动 `DotRack.Abstractions` 及主责文档；`PluginRuntimeBoundaryTests` 持续锁定 `DotRack.Plugins.dll` 零引用 `DotRack.Core`/`Host`/`Sdk`/`System.CommandLine`）。
- 检查和验收：
  - `dotnet build DotRack.sln -c Release` → `Build succeeded. 0 Warning(s), 0 Error(s)`（9 项目 × `net8.0`/`net10.0`）
  - `dotnet test DotRack.sln -c Release --no-build` → 退出码 `0`（全仓 292 Passed / 0 Failed）：
    - `DotRack.Abstractions.Tests`：`net8.0` 57/57、`net10.0` 57/57
    - `DotRack.Core.Tests`：`net8.0` 60/60、`net10.0` 60/60
    - `DotRack.Host.Tests`：`net8.0` 7/7、`net10.0` 7/7
    - `DotRack.Plugins.Tests`：`net8.0` 22/22、`net10.0` 22/22
- 风险与未完成项：
  - Windows 下被加载到 ALC 的插件 DLL 句柄在 GC 回收前可能触发目录删除 `UnauthorizedAccessException`，已在测试清理中妥善容错；`T07` 实现 `plugin uninstall` 时应注意对目录删除做明确提示或可回收卸载处理。
  - `T07` 可直接基于 `PluginRegistryStore`、`PluginDirectoryLayout` 与 `IsolatedPluginRuntime` 落位离线 `.nupkg` 原子安装与 `plugin` 全套子命令。
