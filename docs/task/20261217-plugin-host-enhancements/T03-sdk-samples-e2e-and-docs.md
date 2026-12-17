# Task / 子任务 T03：sdk-samples-e2e-and-docs

最后修改时间: 2026-12-17 12:39:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261217-plugin-host-enhancements.md`、`docs/plan/20261217-plugin-host-enhancements.md`（`T03`，修订 `r1`）
- 交付与验收：
  1. 确认全仓 `0.0.2` / `HostApiVersion 0.2` 一致性（主责已先行改完 `Directory.Build.props`、`DotRack.Sdk.props`、`GenerateDotRackPluginManifestTask.cs`、`HostMetadata.cs`、`PluginScaffolder.cs`、`PluginManifest.cs`、`samples/MinimalPlugin/MinimalPlugin.csproj`、`ManifestValidationAndChecksumTests.cs`）；如 `DotRack.Plugins.Tests` / `DotRack.Host.Tests` 存在残留 `0.1` 期望值一并修正；
  2. 在 `tests/TestPlugins/BasicTestPlugin/BasicPluginEntry.cs` 新增挂载于 `hello` 下的嵌套子命令（不改变顶层命令数），并在 `tests/DotRack.Host.Tests/Plugins/PluginLifecycleE2ETests.cs` 补齐双目标真实子进程 E2E（覆盖 `A02` 二进制 `stdin`/`stdout`/`stderr`、`A03` 隔离插件 `--` 透传、`A04` `DOTRACK_LOGGING__LEVEL=Information` + 任意退出码 `42`/`127`/`255`、`A05` 跨进程 `ISecretStore` 隔离持久化）；
  3. 同步更新活文档（`README.md`、`docs/architecture.md`、`docs/plugin-development.md`、`docs/private-sources-and-ops.md`），写明 `0.0.2`、`HostApiVersion 0.2`、`ICommandStreams`、`IOutputWriter.Flush()`、`--` 透传契约、`logging:level`、任意退出码透传与 `ISecretStore`（含与 `TextWriter` 混用前 `Flush()` 约定）；
  4. 执行全量双目标构建/测试与 `bash scripts/verify-e2e.sh` 全新环境 5 分钟闭环验证（`A01`–`A06`）。
- 工作范围与直接依赖：依赖 `T02`（`accepted`）；可写 `src/DotRack.Sdk/**`、`tests/**`、`samples/**`、`docs/**`、`README.md`（保留工作区已有 `T01`/`T02` 及升版改动，不覆盖回滚）
- 技术方案与检查：`dotnet build DotRack.sln -c Release`、`dotnet test DotRack.sln -c Release`、`bash scripts/verify-e2e.sh`、`git diff --check`；严禁擅自 `git commit`/`git push`，验收后由主责统一提交收口

## Handoff and reception / 交接与接收

- 分配与授权：频道 `<channel-id>` 任务 `#4`，分配编号 `A03-01`，执行者 `开发（<member-dev>，antigravity / gemini-4-neon / high）`，授权依据消息 `#5`、`#7`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基于 `49099ae` + 已验收工作区 `T01`/`T02` 交付）
- 回报位置与渠道：写入本任务文档 `Handoff and reception`（接收记录）与 `Progress and submission`（进展与交付），完成后通过 Conflua `message_publish` 发回频道 `<channel-id>` 并 `@产品`（引用任务派发消息）
- 接收记录：2026-12-17 12:31 `开发（<member-dev>）` 已接收任务 `#4`（`A03-01`），基于工作区 `<workspace>/dotrack`（`develop`，含 `T01`/`T02` 及升版改动）开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成全部交付项并完成必跑验收检查，无阻塞；任务 `#4` 保持 `in_progress` 待主责真 diff 验收后统一收口（未执行 `git commit`/`git push`）。
- 交付：
  1. **残留 `0.1`/`0.0.1` 默认值与配置对齐 `0.2`/`0.0.2`**：
     - `src/DotRack.Sdk/Tasks/GenerateDotRackPluginManifestTask.cs`（兜底 `?? "0.2"`）
     - `src/DotRack.Sdk/Tasks/SdkManifestModel.cs`（默认 `HostApiVersion = "0.2"`）
     - `tests/TestPlugins/Directory.Packages.props`（默认 `DotRackSdkPackageVersion = 0.0.2`）
     - `samples/README.md`（同步 `DotRack.Sdk` 默认 `0.0.2` 说明）
  2. **隔离假插件嵌套子命令与双目标真实子进程 E2E**：
     - `tests/TestPlugins/BasicTestPlugin/BasicPluginEntry.cs`：在 `hello` 下新增 4 个嵌套子命令（均继承 `CommandBase<HelloCommand>`，顶层命令数保持不变）：`hello pipe`、`hello forward`（`AllowUnmatchedTokens = true`）、`hello log-exit`、`hello secret`。
     - `tests/DotRack.Host.Tests/Plugins/PluginLifecycleE2ETests.cs`：新增 `RunHostRawAsync` 原始字节流子进程执行器及 4 项双目标真实子进程 E2E：
       - `IsolatedPlugin_RawBinaryStreams_PassThroughStdinToStdoutAndStderrLosslessly`（`A02`：含 `\0` 与 `0x80`/`0xC0`/`0xFE`/`0xFF` 非 UTF-8 字节的 `stdin` → `stdout`/`stderr` 无损透传及重定向校验）；
       - `IsolatedPlugin_DoubleDashPassthrough_ForwardsReservedHostFlagsVerbatim`（`A03`：`hello forward --output json -t env-a -- --help -h --version --output yaml --profile remote-prof --verbose --no-plugin -- nested` 原样透传且不干扰宿主状态）；
       - `IsolatedPlugin_LoggingLevelAndCustomExitCodes_PropagateCleanly`（`A04`：默认 `Warning` 抑制 `Info`、`DOTRACK_LOGGING__LEVEL=Information` 仅写 `stderr` 且 `--output json` 的 `stdout` 纯净、自定义退出码 `42`/`127`/`255` 准确传播）；
       - `IsolatedPlugin_SecretStore_PersistsAcrossSubprocessesIsolatedFromCredentials`（`A05`：经 `context.Secrets` + `AllowClearTextFallback = true` 跨两次真实子进程读写与列举删除，落盘于 `<DOTRACK_HOME>/config/secrets/<scope>.json`，与 `credentials.json` 及 `config.json` 物理隔离）。
  3. **活文档同步**：
     - `README.md`、`docs/architecture.md`、`docs/plugin-development.md`、`docs/private-sources-and-ops.md`：全面记录 `0.0.2`、`HostApiVersion 0.2`、`ICommandStreams`、`IOutputWriter.Flush()`（含与原始流混用前 `Flush()` 约定）、`--` 透传契约、`logging:level`、任意 `0–255` 退出码透传及作用域隔离 `ISecretStore`。
- 版本和证据：工作区 `<workspace>/dotrack`（分支 `develop`，基于 `49099ae` + 工作区 `T01`/`T02` 及升版改动；未提交）。已核查 `samples/` 与 `tests/TestPlugins/` 下零 `bin`/`obj` 目录残留。
- 检查和验收：
  - `dotnet build DotRack.sln -c Release`：通过（`0 Warning(s)`，`0 Error(s)`，覆盖 `net8.0;net10.0`）；
  - `dotnet test DotRack.sln -c Release --no-build`：全绿（双目标共 498/498 通过，0 失败，0 跳过：`Abstractions.Tests` 58×2、`Core.Tests` 113×2、`Plugins.Tests` 58×2、`Host.Tests` 20×2）；
  - `bash scripts/verify-e2e.sh`（Git Bash 执行）：通过（`0.0.2` 5 主包打包 + `dotnet tool install` + `plugin init` + 双目标 `dotnet pack` 零警告 + 本地目录源安装 + `text`/`json` 执行 + 敏感配置掩码/`--reveal` + 补全 + `doctor --skip-network` `healthy: true`，总耗时 26s）；
  - `git diff --check`：通过（退出码 `0`，零空白/格式问题）。
- 风险与未完成项：无（Windows 环境下默认 `PATH` 的 `bash` 指向 WSL bash，在 Windows 上需经 Git Bash 运行 `scripts/verify-e2e.sh`，已用 Git Bash 完整实测通过）。
