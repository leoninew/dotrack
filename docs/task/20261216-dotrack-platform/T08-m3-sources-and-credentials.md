# Task / 子任务 T08：m3-sources-and-credentials

最后修改时间: 2026-12-16 10:20:00

## Review status / 审查状态

Draft

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T08`、方案修订 `r1`
- 交付与验收：实现私有 NuGet 源配置（`<ConfigDir>/sources.json`）、5 级跨平台凭据体系（`ICredentialStore`）、多认证协议适配（Basic/PAT/API Key/Bearer/`nuget.config` 兼容）与 `source add/remove/list/enable/disable` 命令；覆盖意图验收编号 `A09`
- 工作范围与直接依赖：
  - 可写范围：`src/DotRack.Plugins/Sources/**`、`src/DotRack.Plugins/Commands/Source*`、`tests/DotRack.Plugins.Tests/Sources/**`
  - 直接依赖：`T07` 已审查接受且 M2 整体验收通过
- 技术方案与检查：
  1. 实现 `<ConfigDir>/sources.json` 管理（默认初始化公有 `nuget.org`），支持 NuGet V3/V2 Feed 与本地目录源；严禁在 `sources.json` 写入明文密码。
  2. 实现 5 级跨平台凭据解析链：`--password-stdin`/`--password-env` > `DOTRACK_SOURCE_<NORMALIZED_NAME>_*`（兼 `NuGetPackageSourceCredentials_<Name>`） > `sources.json` `secretRef: env:<VAR>` > `ICredentialStore`（Windows DPAPI、macOS Keychain / Linux Secret Service、无头环境仅在显式 `--store-password-in-clear-text` 时写 `0600` 权限 `<ConfigDir>/credentials.json` 并在读取发现权限过宽时向 `stderr` 告警） > 可选 `nuget.config` 回退（`--nuget-config` / `DOTRACK_NUGET_CONFIG` / `plugins.useNuGetConfig=true`）。
  3. 实现 Basic/PAT（`PackageSourceCredential`）、API Key（`X-NuGet-ApiKey` 或自定义 Header）与 Bearer Token（`DelegatingHandler`）认证注入，及可选非交互默认保护的 NuGet Credential Provider 挂接。
  4. 实现 `source add/remove/list/enable/disable` 内置命令（支持 `--output text|json`）。
  5. 检查入口：`dotnet test tests/DotRack.Plugins.Tests/DotRack.Plugins.Tests.csproj`（覆盖凭据优先级、各认证头构造、Windows/POSIX 权限告警与 `nuget.config` 兼容）。
  6. 风险：跨平台 Keyring 在无桌面环境（CI/容器）需可注入 Mock 抽象并优雅提示切换 `env:`。

## Handoff and reception / 交接与接收

- 分配与授权：待 M2 验收完成并获 M3 授权后登记
- 工作区、基线和前置版本：`<workspace>/dotrack`（待填 M2 交付版本）
- 回报位置与渠道：更新本节下方进度与交付记录，并在频道 `0SHW8F4Q402JV` 同步频道任务状态
- 接收记录：待分配后填写

## Progress and submission / 进展与交付

- 进展与阻塞：待启动
- 交付：待交付
- 版本和证据：待补充
- 检查和验收：待运行
- 风险与未完成项：无
