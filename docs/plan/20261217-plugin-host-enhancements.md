# Plan / 计划：plugin-host-enhancements

最后修改时间: 2026-12-17 12:24:00

## Review status / 审查状态

Accepted

## Intent basis / 意图依据

- 总意图：[docs/intent/20261217-plugin-host-enhancements.md](../intent/20261217-plugin-host-enhancements.md)（状态：`Accepted`）
- 授权来源：Conflua 频道 `<channel-id>` 消息 `#3`、`#5`
- 覆盖验收标准：`A01`–`A06`

## Technical decisions / 技术设计与决策

1. **纯 BCL 契约扩展与版本演进（`Dotrack.Abstractions`）**：
   - 新增 `Dotrack.Abstractions.Output.ICommandStreams`（`TextReader StandardInput`、`IsInputRedirected` / `IsOutputRedirected` / `IsErrorRedirected`、`OpenStandardInput()` / `OpenStandardOutput()` / `OpenStandardError()`）；
   - 在 `IOutputWriter` 新增 `Flush()`；
   - 新增 `Dotrack.Abstractions.Security.ISecretStore`、`SecretStoreOptions` 与 `SecretStoreException`；
   - 在 `ICommandContext` 新增 `ICommandStreams Streams { get; }` 与 `ISecretStore Secrets { get; }`；
   - `HostApiVersion.Current` 演进为 `0.2`（`CurrentVersionString = "0.2"`），`Directory.Build.props` 中 `VersionPrefix` 升至 `0.0.2`；`Dotrack.Abstractions` 保持零第三方新增依赖（仅 5 程序集共享白名单，基线 `8.0.x`）。
2. **可注入流实现与防 `Console` 静态泄露（`Dotrack.Core` / `Dotrack.Host`）**：
   - 新增 `ConsoleCommandStreams`（真实进程模式代理 `Console.In` / `Console.OpenStandard*` / `Console.Is*Redirected`）与 `InjectedCommandStreams`（测试或白标宿主注入模式）；
   - 当 `DotrackHostBuilder` / `CommandInvocationOptions` 注入自定义 `TextWriter`（`UseStandardOutput`/`UseStandardError`）或 `TextReader`（`UseStandardInput`）但未显式注入原始 `Stream` 时，`InjectedCommandStreams` 自动通过不关闭底层 writer 的 UTF-8 桥接流路由至注入的 writer/reader，确保单测绝不泄露到真实进程 `Console`；若调用 `UseStandardStreams(ICommandStreams)` 则直接使用自定义二进制流实现。
3. **`--` 透传分隔符与 `AllowUnmatchedTokens` 契约锁定（`Dotrack.Core`）**：
   - `Stage0ArgumentParser` 遇 `--` 立即停止扫描，保证 `--` 之后的参数不触发 Stage 0 全局开关；
   - 在 `CommandEngine` / `SystemCommandLineAdapter` 实测并校验 `--` 后的 `--help`、`-h`、`--version`、`--output json`、`--profile`、`--verbose`、`--no-plugin`、嵌套 `--`（如 `git checkout -- file`）在「无位置参数 + `AllowUnmatchedTokens=true`」与「末尾变长 `[Argument]`」两种声明方式下的行为，如遇 `System.CommandLine` 偏差则修正适配层并由单测与真实子进程 E2E 锁死。
4. **分层可配 `stderr` 日志与即时刷新（`Dotrack.Core`）**：
   - 在 `LayeredConfigurationLoader` 新增 `LoggingLevelKey = "logging:level"`；
   - `DotrackHostBuilder` 从合并配置解析 `logging:level`（支持 `LogLevel` 全部枚举值，大小写不敏感；非法值报用法错误退出码 `2`，`doctor` 回退容错）；`--verbose` 保证最低级别不高于 `Debug`（不降级显式 `Trace`）；
   - `StderrLoggerProvider` 每次写入后 `Flush()`，保障长驻进程与管道场景日志实时输出且绝不污染 `stdout`。
5. **跨平台作用域隔离机密存储（`Dotrack.Core` / `Dotrack.Host`）**：
   - `Dotrack.Core` 引用中央包管理的 `System.Security.Cryptography.ProtectedData`（仅在 Windows 调用 DPAPI），新增 `CrossPlatformSecretStore : ISecretStore` 及可注入 `ISecretKeyring` / `ISecretFilePermissionProvider`；
   - 严格校验 `scope`（仅允许 `^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$` 且拒绝 `..`，彻底杜绝路径遍历），原子持久化至 `<ConfigDir>/secrets/<scope>.json`，与 `Dotrack.Plugins` 的 `<ConfigDir>/credentials.json` 物理隔离；
   - Windows 使用 DPAPI（`CurrentUser`），非 Windows 优先 `ISecretKeyring`，无头环境默认抛出 `SecretStoreException`，仅在 `options.AllowClearTextFallback == true` 时写入 POSIX `0600` 文件；读取时若权限过宽则写 `stderr` 告警；
   - `DotrackHostBuilder` 自动注册默认 `ISecretStore` 单例并支持 `UseSecretStore(ISecretStore)` 覆盖注入。
6. **恢复与回滚**：按 `T01 → T02 → T03` 串行推进；任一子任务未过 `dotnet build Dotrack.sln -c Release` 与 `dotnet test Dotrack.sln -c Release` 双目标门禁前不进入下一任务。

## Implementation steps / 实施步骤

1. **`T01`（`src/Dotrack.Abstractions/**`、`tests/Dotrack.Abstractions.Tests/**`）**：新增 `ICommandStreams`、`ISecretStore`、`SecretStoreOptions`、`SecretStoreException`，扩展 `IOutputWriter.Flush()`、`ICommandContext.Streams`/`Secrets`，演进 `HostApiVersion` 至 `0.2`，更新并新增契约纯度与版本单测。
2. **`T02`（`src/Dotrack.Core/**`、`src/Dotrack.Host/**`、`tests/Dotrack.Core.Tests/**`、`tests/Dotrack.Plugins.Tests/**`、`tests/Dotrack.Host.Tests/**`）**：实现 `ConsoleCommandStreams`/`InjectedCommandStreams`、`CrossPlatformSecretStore`、`logging:level` 配置与 `StderrLoggerProvider` 刷新、修正并验证 `--` 透传契约、适配全套测试夹具并新增完整单测覆盖 `A02`–`A05`。
3. **`T03`（`Directory.Build.props`、`src/Dotrack.Sdk/**`、`tests/TestPlugins/**`、`samples/**`、`tests/Dotrack.Host.Tests/**`、`docs/**`、`README.md`）**：升级 `VersionPrefix = 0.0.2` 与 `Dotrack.Sdk` 默认 `0.2`/`0.0.2`，新增双目标真实子进程 E2E（二进制 `stdin`/`stdout`/`stderr`、`--` 透传、任意 `0–255` 退出码、`logging:level`、`ISecretStore` 插件调用），更新 `samples/` 与活文档，执行全量双目标构建测试、`samples/` 构建测试与 `bash scripts/verify-e2e.sh` 终验并写验证报告。

## Tasks and coordination / 子任务与协调

- 方案修订、权威协调根与主责：修订 `r1`；权威协调根与代码工作区均为 `<workspace>/dotrack`（分支 `develop`，基线 `49099ae`）；主责与执行者为 `产品（<member-lead>）`；动态任务状态同步维护于 Conflua 频道 `<channel-id>` 的 `Task`（父任务 `#1`，子任务 `#2`–`#4`）。
- 阶段授权：Conflua 频道 `<channel-id>` 消息 `#3`、`#5`（授权前置完成底座增强并按 `0.0.2` / `HostApiVersion 0.2` 推进）。

| ID | 频道任务 | 任务文档 | 直接前置任务与版本要求 | 预期交付与验收归属 |
| --- | --- | --- | --- | --- |
| T01 | `#2` | `docs/task/20261217-plugin-host-enhancements/T01-abstractions-streams-and-secrets.md` | 无（基线 `49099ae`） | `Dotrack.Abstractions` 契约扩展、`HostApiVersion 0.2` 与纯度/契约单测（`A01`） |
| T02 | `#3` | `docs/task/20261217-plugin-host-enhancements/T02-core-engine-and-secret-store.md` | `T01`（`accepted`） | `Dotrack.Core`/`Host` 流实现、`--` 透传契约、`logging:level`、`CrossPlatformSecretStore` 及单测（`A02`, `A03`, `A04`, `A05`） |
| T03 | `#4` | `docs/task/20261217-plugin-host-enhancements/T03-sdk-samples-e2e-and-docs.md` | `T02`（`accepted`） | `0.0.2` 版本同步、`Dotrack.Sdk`/假插件/`samples/`、双目标真实子进程 E2E、`verify-e2e.sh` 与活文档（`A01`–`A06`） |

- 集成顺序与责任：串行执行 `T01 → T02 → T03`（`T01` 变更公共契约，`T02` 落地核心实现，`T03` 统一升版、跑双目标 E2E 与 5 分钟全新环境闭环验证），全部完成后形成 `docs/verification/20261217-plugin-host-enhancements.md`。
- 分配历史：
  - `2026-12-17 12:24`：`T01`（频道 `#2`）、`T02`（频道 `#3`）由主责 `产品（<member-lead>）` 实施并通过双目标单测验收（`Abstractions.Tests` 58/58 × 2，`Core.Tests` 113/113 × 2，0 Warning；频道 `#2`/`#3` 已置 `done`）。
  - `2026-12-17 12:30`：按消息 `#7` 授权拉起 `开发（<member-dev>，antigravity / gemini-4-neon / high）`，派发 `T03`（频道 `#4`，分配编号 `A03-01`），由主责统筹验收。
  - `2026-12-17 12:42`：主责已逐文件审查 `T03` 真实 `git diff` 并独立复验全量双目标构建（0 Warning）、测试（498/498 全绿）及 `scripts/verify-e2e.sh`（26s 闭环通过），验证报告落盘 `docs/verification/20261217-plugin-host-enhancements.md`，频道 `#4` 与父任务 `#1` 置 `done`。

## Checks and review / 检查与审查记录

- **统一检查入口**：

```bash
dotnet build Dotrack.sln -c Release
dotnet test Dotrack.sln -c Release
dotnet build samples/Dotrack.Samples.sln -c Release
bash scripts/verify-e2e.sh
```

- **用户审查结论**：用户于消息 `#5` 确认 `0.0.2` 版本策略及全部前置意图，总计划置为 `Accepted`，按序推进 `T01` → `T02` → `T03`。
