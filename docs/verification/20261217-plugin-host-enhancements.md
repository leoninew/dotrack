# Verification / 验证：plugin-host-enhancements

最后修改时间: 2026-12-17 12:42:00

## Review status / 审查状态

Accepted

## Scope and integration / 范围与集成

- **意图与计划对齐**：完全对齐 [docs/intent/20261217-plugin-host-enhancements.md](../intent/20261217-plugin-host-enhancements.md) 与 [docs/plan/20261217-plugin-host-enhancements.md](../plan/20261217-plugin-host-enhancements.md)（修订 `r1`，`VersionPrefix = 0.0.2` / `HostApiVersion = 0.2`），无范围偏差。
- **子任务交付与真 diff 审查结果**：
  - `T01`（频道 `#2`，主责实施）：`DotRack.Abstractions` 新增纯 BCL 契约 `ICommandStreams`、`ISecretStore`、`SecretStoreOptions`、`SecretStoreException`，扩展 `IOutputWriter.Flush()` 与 `ICommandContext.{Streams,Secrets}`，`HostApiVersion.Current` 升至 `0.2`；双目标 `Abstractions.Tests` 58/58 × 2 全绿，契约纯度反射断言零新增外部依赖。
  - `T02`（频道 `#3`，主责实施）：`DotRack.Core` / `DotRack.Host` 落地 `ConsoleCommandStreams`、`InjectedCommandStreams`、`CrossPlatformSecretStore`（`<ConfigDir>/secrets/<scope>.json`，Windows DPAPI / 可注入 `ISecretKeyring` / 无头默认拒明文 / 显式 `AllowClearTextFallback` POSIX `0600` 与宽权限告警）、`InMemorySecretStore`、`LayeredConfigurationLoader.LoggingLevelKey`、`StderrLoggerProvider` 实时刷新、`DotRackHostBuilder` 注入扩展与 `--` 透传契约锁定；双目标 `Core.Tests` 113/113 × 2 全绿。
  - `T03`（频道 `#4`，分配编号 `A03-01`，`开发 <member-dev>` 交付，主责已逐文件审查真实 `git diff` 并独立复验）：补齐 `0.0.2` / `0.2` 全部默认值（`Directory.Build.props`、`DotRack.Sdk`、`samples/`、`tests/TestPlugins/`），在 `BasicTestPlugin` 新增 4 个嵌套子命令（`hello pipe/forward/log-exit/secret`，顶层命令数不变），在 `PluginLifecycleE2ETests` 新增 4 项双目标隔离插件真实子进程 E2E，并同步更新 `README.md`、`docs/architecture.md`、`docs/plugin-development.md`、`docs/private-sources-and-ops.md`。

## Acceptance results / 验收结果

| 验收 ID | 结果 | 证据或未满足原因 |
| --- | --- | --- |
| A01 | 通过 | `DotRack.Abstractions.Tests`（含 `ContractPurityTests`、`HostApiVersionTests`、`CommandContractsTests`）在 `net8.0`/`net10.0` 双目标 58/58 × 2 全绿；`DotRack.Plugins.Tests`（含 `ManifestValidationAndChecksumTests` 与 SDK 打包测试）58/58 × 2 全绿，零新增非白名单外部依赖。 |
| A02 | 通过 | `CommandStreamsTests` 覆盖 `InjectedCommandStreams` 二进制字节无损往返、多字节 UTF-8 跨块桥接与零 `Console` 泄露；`PluginLifecycleE2ETests.IsolatedPlugin_RawBinaryStreams_PassThroughStdinToStdoutAndStderrLosslessly` 在双目标真实子进程中验证含 `\0` 与非 UTF-8 字节（`0x80`/`0xC0`/`0xFE`/`0xFF`）的 `stdin` → `stdout`/`stderr` 无损透传及重定向探测。 |
| A03 | 通过 | `DoubleDashPassthroughTests` 覆盖 `AllowUnmatchedTokens` 与变长 `[Argument]`、`--` 前置全局选项与空 `--`；`PluginLifecycleE2ETests.IsolatedPlugin_DoubleDashPassthrough_ForwardsReservedHostFlagsVerbatim` 在双目标隔离插件真实子进程中验证 `--output json -t env-a -- --help -h --version --output yaml --profile remote-prof --verbose --no-plugin -- nested` 原样透传且零截胡。 |
| A04 | 通过 | `DoubleDashPassthroughTests.HostBuilder_LoggingLevelConfiguration_ControlsStderrWithoutPollutingStdoutJson` 覆盖默认 `Warning`、`DOTRACK_LOGGING__LEVEL=Information`、`--verbose` 不降级 `Trace` 及非法值返回退出码 `2`；`PluginLifecycleE2ETests.IsolatedPlugin_LoggingLevelAndCustomExitCodes_PropagateCleanly` 在双目标隔离插件真实子进程中验证 `Information` 仅走 `stderr`、`--output json` 纯净及任意自定义退出码 `42`/`127`/`255` 准确传播。 |
| A05 | 通过 | `CrossPlatformSecretStoreTests` 覆盖 scope 遍历拦截、与 `credentials.json` 物理隔离、Windows DPAPI 加密与损坏密文异常处理、Keyring 路径、无头默认拒绝明文、`0600` 强制与 `0644` 告警；`PluginLifecycleE2ETests.IsolatedPlugin_SecretStore_PersistsAcrossSubprocessesIsolatedFromCredentials` 验证跨两次隔离插件子进程 CRUD 并落盘至 `<DOTRACK_HOME>/config/secrets/<scope>.json`。 |
| A06 | 通过 | 全仓 `dotnet build` 0 Warning、全套 `dotnet test` 双目标 498/498 全绿（含 `SamplesAndDxE2ETests` 对 `MinimalPlugin` + `WhiteLabelHost` 的双目标打包与运行闭环）、`scripts/verify-e2e.sh` 26s 闭环通过、活文档全部同步、`samples/` 与 `tests/TestPlugins/` 零 `bin`/`obj` 残留。 |

## Check results / 检查结果

| 命令或检查 | 实际结果或未运行原因 |
| --- | --- |
| `dotnet build DotRack.sln -c Release`（Windows / .NET 10 SDK） | 通过：`Build succeeded. 0 Warning(s), 0 Error(s)`（覆盖 `net8.0;net10.0`） |
| `dotnet test DotRack.sln -c Release --no-build` | 通过：双目标合计 **498/498**（`Abstractions.Tests` 58×2、`Core.Tests` 113×2、`Plugins.Tests` 58×2、`Host.Tests` 20×2），0 失败、0 跳过 |
| `bash scripts/verify-e2e.sh`（Git Bash） | 通过：`0.0.2` 5 主包 + 3 符号包打包、`dotnet tool install`、`plugin init`、双目标 `dotnet pack` 零警告、本地目录源安装、执行、敏感配置掩码/`--reveal`、补全与 `doctor --skip-network` `healthy: true`，耗时 26s |
| `git diff --check` | 通过：退出码 `0`，零空白/格式问题 |
| 残余构建产物巡检（`samples/`、`tests/TestPlugins/`） | 通过：零 `bin`/`obj` 目录残留 |

## Risks and conclusion / 风险与结论

- **环境说明**：本机验证环境为 Windows（.NET 10 SDK + .NET 8/10 运行时），Linux/macOS POSIX `0600` 行为通过 `CrossPlatformSecretStoreTests` 的 `FakePermissionProvider` 与 `simulateWindows: false` 路径完成单元覆盖，真实 POSIX 文件权限由跨平台 GitHub Actions CI 流水线复核。
- **验收结论**：`plugin-host-enhancements`（`v0.0.2` / `HostApiVersion 0.2`）满足 `A01`–`A06` 全部验收标准，建议按用户授权提交至 `develop` 分支（并按需决定是否打 `v0.0.2` tag 及推送），随后正式进入 `dotrack-mirror` 建仓与阶段 1（`mirror-mvp`）SpecFlow。
