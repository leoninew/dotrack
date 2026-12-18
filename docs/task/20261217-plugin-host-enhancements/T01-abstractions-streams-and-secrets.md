# Task / 子任务 T01：abstractions-streams-and-secrets

最后修改时间: 2026-12-17 12:26:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261217-plugin-host-enhancements.md`、`docs/plan/20261217-plugin-host-enhancements.md`（`T01`，修订 `r1`）
- 交付与验收：`Dotrack.Abstractions` 契约扩展（`ICommandStreams`、`IOutputWriter.Flush()`、`ISecretStore`/`SecretStoreOptions`/`SecretStoreException`、`ICommandContext.Streams`/`Secrets`）与 `HostApiVersion` 升至 `0.2`，补齐 `Dotrack.Abstractions.Tests` 纯度与契约单测（`A01`）
- 工作范围与直接依赖：可写 `src/Dotrack.Abstractions/**`、`tests/Dotrack.Abstractions.Tests/**`；无前置任务（基线 `49099ae`）
- 技术方案与检查：保持 `Dotrack.Abstractions` 零第三方非白名单依赖（纯 BCL 类型），编译与 `Dotrack.Abstractions.Tests` 双目标全绿

## Handoff and reception / 交接与接收

- 分配与授权：频道 `<channel-id>` 任务 `#2`，执行者 `产品（<member-lead>）`，授权依据消息 `#5`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基线 `49099ae`）
- 回报位置与渠道：本任务文档 `Progress and submission` + 频道 `<channel-id>` 任务 `#2`
- 接收记录：`2026-12-17 12:24`，`产品（<member-lead>）` 已核对工作区与基线，启动 `T01`

## Progress and submission / 进展与交付

- 进展与阻塞：已完成，无阻塞
- 交付：`2026-12-17 12:26`，新增 `src/Dotrack.Abstractions/Output/ICommandStreams.cs`、`src/Dotrack.Abstractions/Security/{ISecretStore,SecretStoreOptions,SecretStoreException}.cs`；扩展 `IOutputWriter.Flush()` 与 `ICommandContext.{Streams,Secrets}`；升级 `HostApiVersion.Current` 为 `0.2`；同步更新 `tests/Dotrack.Abstractions.Tests/{HostApiVersionTests,CommandContractsTests}.cs`
- 版本和证据：工作区变更基于 `49099ae`；零新增外部依赖，契约纯度反射断言全绿
- 检查和验收：`dotnet test tests/Dotrack.Abstractions.Tests/Dotrack.Abstractions.Tests.csproj -c Release` 双目标全绿（`net8.0`: 58/58，`net10.0`: 58/58，0 Warning）
- 风险与未完成项：无，已解锁 `T02`
