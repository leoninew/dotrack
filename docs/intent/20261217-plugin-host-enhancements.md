# Intent / 意图：plugin-host-enhancements

最后修改时间: 2026-12-17 12:23:00

## Review status / 审查状态

Accepted

## Background and goals / 背景与目标

- 在规划首个正式业务插件「命令行镜像（`dotrack-mirror`）」并对 `Dotrack` 底座（`v0.0.1` / `HostApiVersion 0.1`）进行适配性实测体检时，识别出 **4 个面向通用插件生态的真实底座缺口**，需在业务插件开发前作为独立前置任务补齐：
  1. **缺少 `stdin` 与原始二进制流契约**：`ICommandContext` / `IOutputWriter` 仅提供 `TextWriter`（`StandardOutput` / `StandardError`），缺少标准输入（`StandardInput`）与原始字节 `Stream`（及重定向探测），导致管道输入与二进制输出插件无法在零 `Console` 静态耦合、可测试的前提下工作。
  2. **`--` 透传分隔符与 `AllowUnmatchedTokens` 缺乏契约保障**：`Stage0ArgumentParser` 虽在遇 `--` 时停止早解析且存在 `AllowUnmatchedTokens`，但命令引擎尚无端到端契约测试锁定 `--` 后透传 `--help`/`-h`/`--output`/`--profile`/`--verbose`/`--version` 等 token 的行为，包装/转发型命令极易被宿主全局选项或帮助动作误拦截。
  3. **长驻运行类插件的日志级别、实时刷新与非标准退出码契约不足**：`DotrackHostBuilder` 当前硬编码非 `--verbose` 下最低日志级别为 `LogLevel.Warning`，无法通过分层配置控制 `stderr` 日志级别；同时对长驻/流式输出刷新及包装命令透传任意 `0–255` 退出码缺少明确契约与双目标真实子进程回归测试。
  4. **机密/凭据存储能力未向插件开放**：`CrossPlatformCredentialStore`（Windows DPAPI / Keyring / POSIX `0600` 原子落盘）目前封闭在 `Dotrack.Plugins.Sources` 内部并与 NuGet 源模型耦合，业务插件无法复用统一的安全机密落盘能力（被迫明文落入 `config.json` 或各自重复造轮子）。
- 本轮目标：在不破坏 `Dotrack.Abstractions` 契约纯粹性与 5 包依赖拓扑的前提下，将上述 4 项通用能力沉淀进 Dotrack 平台底座（`v0.0.2` / `HostApiVersion 0.2`，双目标 `net8.0;net10.0`），为 `dotrack-mirror` 及后续所有业务插件提供稳定、安全、可测试的运行时能力。

## Scope / 范围

### 纳入范围（In-Scope）

1. **标准输入与原始字节流契约（`Dotrack.Abstractions` + `Dotrack.Core` + `Dotrack.Host`）**：
   - 在 `Dotrack.Abstractions.Output` 新增零第三方依赖的标准流抽象 `ICommandStreams`（暴露 `TextReader StandardInput`、按需打开原始字节流 `OpenStandardInput()` / `OpenStandardOutput()` / `OpenStandardError()`，以及 `IsInputRedirected` / `IsOutputRedirected` / `IsErrorRedirected`），挂载至 `ICommandContext.Streams` 并注册于 DI；
   - 在 `IOutputWriter` 新增 `Flush()`，确保流式/长驻命令可显式刷新输出；
   - 在 `DotrackHostBuilder` 与 `CommandInvocationOptions` 提供可注入的 `UseStandardInput(...)` / `UseStandardStreams(...)`，保持单测与白标宿主零 `Console` 静态耦合（仅注入 `TextWriter` 时自动安全桥接，绝不回退泄露到真实进程控制台）。
2. **`--` 透传分隔符与 `AllowUnmatchedTokens` 行为修正及契约锁定（`Dotrack.Core` + `Dotrack.Host`）**：
   - 明确并验证 `--` 之后所有参数（含 `--help`、`-h`、`--version`、`--output json`、`--profile`、`--verbose`、`--no-plugin`、内嵌 `--` 及任意未知选项）不会被 Stage 0、`System.CommandLine` 递归全局选项或 `HelpAction` 截胡，而是确定性地传递至命令（末尾变长 `[Argument]` 或 `ICommandContext.UnmatchedTokens`）；
   - 如发现在 `System.CommandLine 2.0` 适配层或 `CommandEngine` 存在边界拦截偏差，一并修复并用单测 + 双目标真实子进程 E2E 锁死。
3. **长驻运行体验与非标准退出码透传契约（`Dotrack.Core` + `Dotrack.Host` + 文档）**：
   - 在 `DotrackHostBuilder` 支持通过分层配置（`logging:level` / `DOTRACK_LOGGING__LEVEL`，支持 `Trace`/`Debug`/`Information`/`Warning`/`Error`/`Critical`/`None`）配置 `StderrLoggerProvider` 最低级别（`--verbose` 保证至少 `Debug` 且不降级 `Trace`），全部日志继续严格隔离于 `stderr` 并在每行写入后即时 `Flush()`；
   - 明确并测试验证包装/转发型命令透传任意 `0–255` 退出码（如 `42`、`127`、`255`）及取消后优雅收尾退出码的双目标真实子进程传播，同步更新架构与插件开发文档。
4. **作用域隔离的跨平台插件机密存储契约（`Dotrack.Abstractions` + `Dotrack.Core` + `Dotrack.Host`）**：
   - 在 `Dotrack.Abstractions.Security` 新增极简纯契约 `ISecretStore`、`SecretStoreOptions` 与 `SecretStoreException`（按独立作用域 `scope` 读写删列机密，不暴露任何 NuGet 类型与宿主源凭据实现），挂载至 `ICommandContext.Secrets` 并注册于 DI；
   - 在 `Dotrack.Core` 提供默认跨平台实现 `CrossPlatformSecretStore`（复用与 `Dotrack.Plugins` 一致的安全语义：Windows DPAPI、可注入 `ISecretKeyring`、无头环境默认拒绝静默明文、显式允许后原子写入 POSIX `0600` 文件并在权限过宽时写 `stderr` 告警），存储于 `<ConfigDir>/secrets/<scope>.json`，与宿主 NuGet 源 `<ConfigDir>/credentials.json` 严格物理隔离；支持 `DotrackHostBuilder.UseSecretStore(...)` 注入测试替身。
5. **契约版本演进、SDK/示例与文档同步**：
   - 将 `HostApiVersion` 由 `0.1` 演进至 `0.2`，包版本 `VersionPrefix` 升至 `0.0.2`，同步更新 `Dotrack.Sdk`、`samples/`、`docs/architecture.md`、`docs/plugin-development.md`、`README.md` 与全套双目标测试。

### 明确排除（Non-Goals）

- 不在 `dotrack` 主仓引入任何业务插件代码、命令行镜像协议、WebSocket 中继或特定插件配置；
- 不引入交互式 PTY（ConPTY / `openpty` / termios）或终端原始按键抽象；
- 不改变 5 个核心包的依赖方向（`Dotrack.Plugins` 仍严禁依赖 `Dotrack.Core`；`Dotrack.Abstractions` 仍严格保持 5 程序集白名单与 `8.0.x` 抽象下界）。

## Acceptance criteria / 验收标准

- **A01（契约纯度与版本门禁）**：`Dotrack.Abstractions.Tests` 全部反射断言通过，零新增外部非白名单依赖、零解析库/NuGet 泄露；`HostApiVersion` (`0.2`) 与 `Dotrack.Sdk` / `LocalPluginManager` 兼容门禁在双目标下一致通过。
- **A02（`stdin` 与原始字节流）**：单测与双目标真实子进程 E2E 验证命令可通过 `ICommandContext.Streams` 读取管道 `stdin` 文本与原始二进制字节（含 `\0` 与非 UTF-8 字节）并无损写出原始 `stdout`/`stderr` 字节流；在测试注入 `StringWriter`/`MemoryStream` 时零接触真实 `Console`。
- **A03（`--` 参数透传契约）**：单测与双目标真实子进程 E2E 验证 `dotrack <cmd> -- --help -h --version --output json --profile foo --verbose --no-plugin --unknown val -- nested` 完整透传给目标命令执行体，不触发宿主帮助、版本或全局选项截胡；同时 `--` 之前的宿主全局选项（如 `dotrack <cmd> --output json -- --help`）仍正常生效。
- **A04（可配 `stderr` 日志与任意退出码透传）**：配置 `logging:level=Information` 或 `DOTRACK_LOGGING__LEVEL=Information` 时，`ILogger.LogInformation` 输出至 `stderr` 且不污染 `--output json` 的 `stdout`；双目标真实子进程验证命令返回任意自定义退出码（如 `42`、`127`、`255`）准确传播至 OS 进程退出码。
- **A05（跨平台插件机密存储）**：单测覆盖 `ISecretStore` 的 CRUD/列举、scope 路径遍历防护、与 `credentials.json` 物理隔离、Windows DPAPI 路径、可注入 Keyring 路径、无头环境默认拒绝静默明文、显式允许后 `0600` 落盘与宽权限 `stderr` 告警；无明文落盘至 `config.json`。
- **A06（全量双目标回归与文档一致）**：`dotnet build Dotrack.sln -c Release`、`dotnet test Dotrack.sln -c Release` 在 `net8.0` 与 `net10.0` 均 0 Warning 全绿，`samples/Dotrack.Samples.sln` 与 `bash scripts/verify-e2e.sh` 闭环验证通过，相关活文档同步更新。

## Workload and decomposition / 工作量与拆分

- 本次 4 项增强聚焦在 `Dotrack.Abstractions`、`Dotrack.Core`、`Dotrack.Host` 与 `Dotrack.Sdk` 及其测试套件，存在清晰的前置依赖（先定契约与 `HostApiVersion 0.2`，再落地 `Core`/`Host` 实现，最后同步 SDK/示例/双目标 E2E 与文档），拆分为 **3 个串行子任务**：
  - `T01`：契约与版本演进（`Dotrack.Abstractions` 新增 `ICommandStreams`、`ISecretStore`、`IOutputWriter.Flush`、`ICommandContext.Streams`/`Secrets` 与 `HostApiVersion 0.2`，补齐 `Dotrack.Abstractions.Tests` 纯度与契约单测）；
  - `T02`：引擎与宿主能力落地（`Dotrack.Core` / `Dotrack.Host` 落地默认流实现、`--` 透传修复与锁定、可配 `logging:level` 与流刷新、跨平台 `ISecretStore` 实现及对应单测）；
  - `T03`：版本 `0.0.2`、`Dotrack.Sdk`/测试假插件/`samples/` 适配、双目标真实子进程 E2E、`verify-e2e.sh` 闭环与活文档同步。

## Questions and decisions / 未决问题与决定

1. **前置独立任务决策（已确认）**：用户于频道 `<channel-id>` 消息 `#3` 明确要求将 Dotrack 底座 4 项实测卡点使用 SpecFlow 记录为单独任务并前置完成。
2. **包版本号与 `HostApiVersion` 演进（已确认）**：用户于频道 `<channel-id>` 消息 `#5` 拍板包版本号升至 **`0.0.2`**，对应 `HostApiVersion` 演进至 **`0.2`**。
3. **`ISecretStore` 作用域与访问入口（已确认）**：按 `<ConfigDir>/secrets/<scope>.json` 与宿主 NuGet 源 `credentials.json` 物理隔离，同时注册于 DI 并暴露为 `ICommandContext.Secrets`，兼顾构造函数注入与命令执行上下文便捷调用。

## Risks and review / 风险与审查记录

- **风险 1（`0.x` 契约严格匹配影响）**：`HostApiVersion` 升至 `0.2` 后，按既有 `0.x` 严格匹配规则，旧 `0.1` 测试假插件和 `samples/MinimalPlugin` 随本轮 `T03` 同步适配新版 `Dotrack.Sdk 0.0.2`；目前无外部已发布业务插件。
- **风险 2（`System.CommandLine 2.0` 对 `--` 的具体行为）**：在 `T02` 实测锁定 `--` 后包含 `--help`、`-h`、`--version`、`--output`、内嵌 `--` 等场景，若 `System.CommandLine` 存在偏差则在适配层做确定性处理。
- **风险 3（`TextWriter` 与原始 `Stream` 混用缓冲错序）**：在契约 XML 注释与 `docs/plugin-development.md` 明确约定“同一调用中文本输出与原始二进制流二选一，或切换前显式调用 `context.Output.Flush()`”。
- **审查记录**：用户于频道 `<channel-id>` 消息 `#5` 确认全部决定并授权推进前置底座任务。本意图文档状态定为 `Accepted`。
