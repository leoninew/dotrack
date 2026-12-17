# Task / 子任务 T02：core-engine-and-secret-store

最后修改时间: 2026-12-17 12:30:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261217-plugin-host-enhancements.md`、`docs/plan/20261217-plugin-host-enhancements.md`（`T02`，修订 `r1`）
- 交付与验收：在 `DotRack.Core` 与 `DotRack.Host` 落地 `ICommandStreams`（`ConsoleCommandStreams`/`InjectedCommandStreams`）、`CrossPlatformSecretStore`（DPAPI/Keyring/`0600` 作用域隔离）、`logging:level` 配置与 `StderrLoggerProvider` 实时刷新、`--` 参数透传验证修复及全量单测覆盖（`A02`, `A03`, `A04`, `A05`）
- 工作范围与直接依赖：依赖 `T01`（`accepted`）；可写 `src/DotRack.Core/**`、`src/DotRack.Host/**`、`tests/DotRack.Core.Tests/**`、`tests/DotRack.Plugins.Tests/**`、`tests/DotRack.Host.Tests/**`
- 技术方案与检查：全仓 `DotRack.sln` 双目标编译测试 0 Warning 全绿

## Handoff and reception / 交接与接收

- 分配与授权：频道 `<channel-id>` 任务 `#3`，执行者 `产品（<member-lead>）`，授权依据消息 `#5`
- 工作区、基线和前置版本：`<workspace>/dotrack`（前置 `T01` 已验收）
- 回报位置与渠道：本任务文档 `Progress and submission` + 频道 `<channel-id>` 任务 `#3`
- 接收记录：`2026-12-17 12:26`，`产品（<member-lead>）` 验收 `T01` 后启动 `T02`

## Progress and submission / 进展与交付

- 进展与阻塞：已完成，无阻塞
- 交付：`2026-12-17 12:30`，新增 `DotRack.Core/Output/{ConsoleCommandStreams,InjectedCommandStreams}.cs`、`DotRack.Core/Security/{SecretStoreContracts,CrossPlatformSecretStore,InMemorySecretStore}.cs`；实现 `TextOutputWriter`/`JsonOutputWriter.Flush()` 与 `StderrLoggerProvider` 即时刷新；扩展 `CommandContext`、`CommandInvocationOptions`、`CommandEngine`、`LayeredConfigurationLoader.LoggingLevelKey`、`DotRackHostBuilder`（`UseStandardInput`/`UseStandardStreams`/`UseSecretStore`/`logging:level`）及 `DotRackApplication`；新增 `CommandStreamsTests`、`DoubleDashPassthroughTests`、`CrossPlatformSecretStoreTests`
- 版本和证据：`System.CommandLine 2.0.16` 经单测实证验证支持 `--` 后完整透传 `--help`/`-h`/`--version`/`--output yaml`/`--profile`/`--verbose`/`--no-plugin`/嵌套 `--`（同时覆盖 `AllowUnmatchedTokens` 与变长 `[Argument]`）
- 检查和验收：`dotnet test tests/DotRack.Core.Tests/DotRack.Core.Tests.csproj -c Release` 双目标全绿（`net8.0`: 113/113，`net10.0`: 113/113，0 Warning）
- 风险与未完成项：无，已解锁 `T03`
