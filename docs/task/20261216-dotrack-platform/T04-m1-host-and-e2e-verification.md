# Task / 子任务 T04：m1-host-and-e2e-verification

最后修改时间: 2026-12-16 10:48:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T04`、方案修订 `r1`
- 交付与验收：完成 `DotRack.Host` 极薄工具入口、Stage 0 早解析 `--no-plugin`、信号→`130` 桥接、`DotRack.Plugins`/`DotRack.Sdk` M1 扩展点占位骨架以及双目标真实子进程 E2E 测试，收口 M1；覆盖意图验收编号 `A05`
- 工作范围与直接依赖：
  - 可写范围：`src/DotRack.Host/**`、`src/DotRack.Plugins/**`（M1 空运行时扩展点接口/占位实现）、`src/DotRack.Sdk/**`（M1 空 `props/targets` 占位骨架）、`tests/DotRack.Host.Tests/**`、`tests/DotRack.Plugins.Tests/**`
  - 直接依赖：`T03` 已审查接受（依赖 `DotRackHostBuilder`、路径、配置与内置命令）
- 技术方案与检查：
  1. **`DotRack.Plugins` 与 `DotRack.Sdk` M1 骨架**：在 `DotRack.Plugins` 定义 `IPluginRuntime` / `ICommandIndexProvider` / `PluginHostOptions` 等接口及 M1 空实现（保证 M1 宿主接入插件探针可测）；在 `DotRack.Sdk` 放置最小可编译 `build/DotRack.Sdk.{props,targets}` 占位文件。
  2. **`DotRack.Host` 极薄入口**：配置 `<PackAsTool>true</PackAsTool>`、`<ToolCommandName>dotrack</ToolCommandName>`、`<TargetFrameworks>net8.0;net10.0</TargetFrameworks>`；实现 `static async Task<int> Main(string[] args)`，接入 `Console.CancelKeyPress` / `PosixSignalRegistration` 信号取消至 `CancellationToken` 并准确返回 `130`。
  3. **Stage 0 早解析验证**：在调用 `IPluginRuntime` 初始化前解析 `--no-plugin` 与 `DOTRACK_NO_PLUGIN=1|true`，通过注入探针断言插件加载器零调用。
  4. **双目标真实子进程 E2E 测试（`DotRack.Host.Tests`）**：分别运行 `net8.0` 与 `net10.0` 编译产物验证：
     - `version`、`config set/get/list/unset/reset/path` 退出码 `0`；
     - 未知选项/缺少必填/校验失败退出码 `2` 且错误写至 `stderr`；
     - 运行期未处理异常退出码 `1` 且错误写至 `stderr`；
     - 取消中断（进程内取消令牌 + 可控中断场景）退出码 `130`；
     - `--output json` 在开启 `--verbose` 时 `stdout` 仍可被 `JsonDocument.Parse` 干净解析、所有日志仅进入 `stderr`。
  5. 检查入口：`dotnet build DotRack.sln -c Release` 与 `dotnet test DotRack.sln -c Release`（`net8.0` & `net10.0` 全绿 0 Warning），同步产出 M1 阶段验证记录 `docs/verification/20261216-dotrack-platform.md`。
  6. 风险：Windows 无独立控制台会话下向子进程发送 `Ctrl+C` 可能影响父测试进程，需隔离进程组或结合宿主内信号/取消测试确保 CI 稳定不误杀测试跑手。

## Handoff and reception / 交接与接收

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A04-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#8`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#7` 与 `#8`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基于已验收 `T03` 工作区快照；勿改 `DotRack.Abstractions` 与主责既有文档，仅更新本任务文档接收与交付章节）
- 回报位置与渠道：开工前将频道任务 `#8` 置 `in_progress` 并更新本节接收记录，完成后更新下方进展/交付章节并通过 Conflua `message_publish` 回报 `@产品`
- 接收记录：2026-12-16 10:46 `开发（0SHWFCJ4W02S4）` 已接收任务 `T04`（频道 `#8`，分配编号 `A04-01`），基于已验收 `T03` 快照核对架构依赖拓扑、`dotnet pack` 零警告要求及双目标真实子进程 E2E 红线，已将频道任务 `#8` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成 `DotRack.Plugins`/`DotRack.Sdk` M1 骨架、`DotRack.Host` 极薄入口与信号桥接、Stage 0 `--no-plugin` 探针以及双目标真实子进程 E2E 与 `dotnet pack` 零警告验证，待主责审查 diff 并进行 M1 整体验收；无阻塞。
- 交付：
  - `src/DotRack.Plugins/`（7 文件，严格仅依赖 `DotRack.Abstractions`，零反向引用 `DotRack.Core` / `System.CommandLine`）：
    - `CommandIndexEntry.cs`、`ICommandIndexProvider.cs`、`PluginHostOptions.cs`、`PluginInitializationContext.cs`、`IPluginRuntime.cs`、`NullCommandIndexProvider.cs`、`NullPluginRuntime.cs`
  - `src/DotRack.Sdk/`（4 文件）：
    - `build/DotRack.Sdk.props`、`build/DotRack.Sdk.targets`、`build/_._`（标准 NuGet 空框架占位，消除 `NU5128` 且零运行时 DLL 污染）、`DotRack.Sdk.csproj`（同步打包至 `build/` 与 `buildTransitive/`）
  - `src/DotRack.Host/`（4 文件）：
    - `SignalCancellationBridge.cs`（接入 `Console.CancelKeyPress` 与 `PosixSignalRegistration` `SIGINT`/`SIGTERM`，按 OS 安全捕获 `PlatformNotSupportedException` 并可安全释放，提供测试隔离模式）
    - `PluginRuntimeBootstrapHook.cs`（在 `DotRack.Host` 内桥接 `DotRack.Core.Hosting.IPluginBootstrapHook` 与 `DotRack.Plugins.IPluginRuntime`，保持清晰单向依赖）
    - `DotRackApplication.cs`（可测试宿主组装入口，捕获取消返回 `ExitCodes.Cancelled` = `130`）
    - `Program.cs`（极薄 `public static async Task<int> Main(string[] args)`，准确传播进程退出码）
  - `tests/DotRack.Plugins.Tests/`（2 文件）：`DotRack.Plugins.Tests.csproj`、`PluginRuntimeBoundaryTests.cs`（含反射断言 `DotRack.Plugins` 零引用 `DotRack.Core`/`Host`/`Sdk`/`System.CommandLine` 及 `NullPluginRuntime` 行为测试）
  - `tests/DotRack.Host.Tests/`（2 文件）：
    - `DotRackApplicationTests.cs`（验证 `--no-plugin`、`DOTRACK_NO_PLUGIN=1`、`DOTRACK_NO_PLUGIN=true` 对 `IPluginRuntime` 0 次调用；验证信号桥接与预取消/执行中取消准确返回 `130`）
    - `HostSubprocessE2ETests.cs`（在独立临时 `DOTRACK_HOME` 下分别用 `net8.0` 与 `net10.0` 编译产物拉起真实 `dotnet DotRack.Host.dll` 子进程，覆盖退出码 `0`/`1`/`2`、`version`/`--version` TFM 校验、`config` 全套链路、`--output json --verbose` 管道纯净度及 `--no-plugin`）
- 版本和证据：工作区未提交改动（基于已验收 `T03` 快照，未改动 `DotRack.Abstractions` 与主责文档，未执行 `git commit`/`push`，验证打包临时目录已清理无 `.nupkg` 残留）。
- 检查和验收：
  - `dotnet build DotRack.sln -c Release` → `Build succeeded. 0 Warning(s), 0 Error(s)`（9 项目 × `net8.0`/`net10.0`）
  - `dotnet test DotRack.sln -c Release --no-build` → 退出码 `0`（全部 4 测试项目 × 双目标，共 254 通过、0 失败）：
    - `DotRack.Abstractions.Tests`：`net8.0` 57/57 Passed、`net10.0` 57/57 Passed
    - `DotRack.Core.Tests`：`net8.0` 60/60 Passed、`net10.0` 60/60 Passed
    - `DotRack.Plugins.Tests`：`net8.0` 3/3 Passed、`net10.0` 3/3 Passed
    - `DotRack.Host.Tests`：`net8.0` 7/7 Passed、`net10.0` 7/7 Passed
  - `dotnet pack DotRack.sln -c Release --no-build -o <temp>` → 退出码 `0`（0 Warning / 0 Error），成功产出全部 5 个包：`DotRack.Abstractions.0.1.0.nupkg`、`DotRack.Core.0.1.0.nupkg`、`DotRack.Plugins.0.1.0.nupkg`、`DotRack.Sdk.0.1.0.nupkg`、`DotRack.Host.0.1.0.nupkg`（已清理临时目录）
- 风险与未完成项：
  - M1 阶段验证文档 `docs/verification/20261216-dotrack-platform.md` 按主责分工留待 M1 整体验收阶段生成。
  - `DotRack.Plugins` 与 `DotRack.Sdk` 当前为 M1 契约/占位骨架，M2 将在此基础上实现 `MetadataLoadContext` 静态扫描打包、Manifest Schema v1、`plugins.json` 与 ALC 隔离运行时。
