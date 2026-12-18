# Task / 子任务 T08：m3-sources-and-credentials

最后修改时间: 2026-12-16 11:48:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T08`、方案修订 `r1`
- 交付与验收：实现私有 NuGet 源配置（`<ConfigDir>/sources.json`）、5 级跨平台凭据体系（`ICredentialStore`）、多认证协议适配（Basic/PAT/API Key/Bearer/`nuget.config` 兼容）与 `source add/remove/list/enable/disable` 命令；覆盖意图验收编号 `A09`
- 工作范围与直接依赖：
  - 可写范围：`Directory.Packages.props`、`src/Dotrack.Plugins/Dotrack.Plugins.csproj`、`src/Dotrack.Plugins/Sources/**`、`src/Dotrack.Plugins/Commands/Source*`、`src/Dotrack.Host/DotrackApplication.cs`、`tests/Dotrack.Plugins.Tests/Sources/**`
  - 直接依赖：`T07` 已审查接受且 M2 整体验收通过（已提交至本地 `develop`：`e1408bb` / `17ff67a`）
- 技术方案与检查：
  1. 实现 `<ConfigDir>/sources.json` 管理（默认初始化公有 `nuget.org`），支持 NuGet V3/V2 Feed 与本地目录源；严禁在 `sources.json` 写入明文密码。
  2. 实现 5 级跨平台凭据解析链：`--password-stdin`/`--password-env` > `DOTRACK_SOURCE_<NORMALIZED_NAME>_*`（兼 `NuGetPackageSourceCredentials_<Name>`） > `sources.json` `secretRef: env:<VAR>` > `ICredentialStore`（Windows DPAPI、macOS Keychain / Linux Secret Service、无头环境仅在显式 `--store-password-in-clear-text` 时写 `0600` 权限 `<ConfigDir>/credentials.json` 并在读取发现权限过宽时向 `stderr` 告警） > 可选 `nuget.config` 回退（`--nuget-config` / `DOTRACK_NUGET_CONFIG` / `plugins.useNuGetConfig=true`）。
  3. 实现 Basic/PAT（`PackageSourceCredential`）、API Key（`X-NuGet-ApiKey` 或自定义 Header）与 Bearer Token（`DelegatingHandler`）认证注入，及可选非交互默认保护的 NuGet Credential Provider 挂接。
  4. 实现 `source add/remove/list/enable/disable` 内置命令（支持 `--output text|json`）。
  5. 检查入口：`dotnet test tests/Dotrack.Plugins.Tests/Dotrack.Plugins.Tests.csproj`（覆盖凭据优先级、各认证头构造、Windows/POSIX 权限告警与 `nuget.config` 兼容）。
  6. 风险：跨平台 Keyring 在无桌面环境（CI/容器）需可注入 Mock 抽象并优雅提示切换 `env:`。

## Handoff and reception / 交接与接收

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A08-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#12`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#28`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基线提交 `17ff67a`；勿执行 `git commit`/`push`，勿改 `Dotrack.Abstractions` 及主责既有文档，仅更新本任务文档接收与交付章节）
- 回报位置与渠道：开工前将频道任务 `#12` 置 `in_progress` 并更新本节接收记录，完成后更新下方进展/交付章节并通过 Conflua `message_publish` 回报 `@产品`
- 接收记录：2026-12-16 11:40 `开发（0SHWFCJ4W02S4）` 已接收任务 `T08`（频道 `#12`，分配编号 `A08-01`），基于 M2 提交基线 `17ff67a` 核对 `docs/architecture.md` 第 6 节、零明文安全红线与 `T09` 认证 `SourceRepository` 衔接需求，已将频道任务 `#12` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成（无阻塞，工作区改动未提交待主责审查）
- 交付：
  - 中央包与项目配置：
    - `Directory.Packages.props`：锁定 `NuGet.Configuration` `7.9.1`、`NuGet.Protocol` `7.9.1`、`System.Security.Cryptography.ProtectedData` `8.0.0`（双目标零 `NU1903` 漏洞告警）
    - `src/Dotrack.Plugins/Dotrack.Plugins.csproj`：新增上述三项依赖，继续严守零引用 `Dotrack.Core`/`Host`/`Sdk`/`System.CommandLine`
  - 源管理与 5 级跨平台凭据体系（`src/Dotrack.Plugins/Sources/`）：
    - `SourceModels.cs`：`PluginSourceAuthType`（`None`/`Basic`/`ApiKey`/`Bearer`）、`PluginSourceDocument`、`PluginSourceEntry`（默认 API Key Header `X-NuGet-ApiKey`）、`SourceOperationException`
    - `PluginSourceStore.cs`：`<ConfigDir>/sources.json` 原子写入（`.tmp` + `File.Move(..., overwrite: true)`），首次读取自动初始化公有 `nuget.org`（`https://api.nuget.org/v3/index.json`，支持用户禁用/删除且不重复回种），`ValidateSecretRef` 严禁裸明文进入 `sources.json`
    - `NuGetConfigSourceReader.cs`：默认关闭的可选 `nuget.config` 兼容读取器（仅经 `--nuget-config <path>`、`<PREFIX>NUGET_CONFIG` 或 `plugins:useNuGetConfig=true` 启用），支持 `%ENV%` 展开与 `NuGetPackageSourceCredentials_<Name>` 解析
    - `CredentialContracts.cs`、`CrossPlatformCredentialStore.cs`：可注入 `ICredentialStore`、`ISystemKeyring`、`IFilePermissionProvider`；Windows 使用 DPAPI（`ProtectedData` + `CurrentUser`，`OperatingSystem.IsWindows()` 守卫零 `CA1416`）存密文至 `<ConfigDir>/credentials.json`；macOS/Linux 使用系统 Keyring，无头环境拒绝静默明文并引导切换 `env:`，仅在显式 `--store-password-in-clear-text` 时写 POSIX `0600` 文件且读取发现权限过宽时向 `stderr` 告警
    - `SourceCredentialResolver.cs`：严格 5 级凭据解析链（`--password-stdin`/`--password-env` > `<PREFIX>SOURCE_<NORMALIZED_NAME>_*` 兼 `NuGetPackageSourceCredentials_<Name>` > `sources.json` `secretRef: env:<VAR>` > `ICredentialStore` > 可选 `nuget.config`）
    - `SourceAuthDelegatingHandler.cs`、`AuthenticatedSourceRepositoryFactory.cs`：Basic/PAT（`PackageSourceCredential` + `Authorization: Basic`）、API Key（默认 `X-NuGet-ApiKey` 或自定义 Header）、Bearer Token（`Authorization: Bearer`）、默认非交互（`nonInteractive: true`，仅 `--interactive` 放开）的 `ICredentialService` 挂接，以及供 `T09` 直接复用的已认证 `SourceRepository` 工厂（启用 GZip/Deflate 自动解压）
    - `ISourceInputProvider.cs`：可注入 `StandardInput` 与环境变量查询抽象
  - 内置 `source` 命令家族与宿主无条件挂接：
    - `src/Dotrack.Plugins/Commands/Source{Command,AddCommand,RemoveCommand,ListCommand,EnableCommand,DisableCommand}.cs`：支持 `--output text|json`、零明文回显、`source add` 重复名预校验防覆盖已有凭据
    - `src/Dotrack.Host/DotrackApplication.cs`：无条件注册源管理服务与 6 个 `source` 命令（`--no-plugin` 下保持可用）
  - 双目标单元测试（`tests/Dotrack.Plugins.Tests/Sources/`）：
    - `PluginSourceStoreAndCredentialsTests.cs`、`SourceAuthAndCommandsTests.cs`（18 条单测 × `net8.0`/`net10.0`）
- 版本和证据：
  - 基于提交 `17ff67a`（工作区未提交，供主责审查真实 diff）
- 检查和验收：
  - `dotnet build Dotrack.sln -c Release`：通过，**0 Warning(s) / 0 Error(s)**（全 9 项目 × `net8.0`/`net10.0`）
  - `dotnet test Dotrack.sln -c Release --no-build`：全绿 **340/340**（0 Failed / 0 Skipped）：
    - `Dotrack.Abstractions.Tests`：`net8.0` 57/57、`net10.0` 57/57
    - `Dotrack.Core.Tests`：`net8.0` 60/60、`net10.0` 60/60
    - `Dotrack.Plugins.Tests`：`net8.0` 43/43、`net10.0` 43/43（含 `Sources` 18/18 × 2 及 `PluginRuntimeBoundaryTests` 依赖拓扑守门）
    - `Dotrack.Host.Tests`：`net8.0` 10/10、`net10.0` 10/10
- 风险与未完成项：
  - macOS Keychain / Linux Secret Service 真实系统后端通过 `ISystemKeyring` 抽象解耦（当前默认内置无头安全回退 `UnavailableSystemKeyring`），后续如有原生桌面 Keyring 绑定需求可直接注入实现类而不破坏现有契约。
