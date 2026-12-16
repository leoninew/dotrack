# Task / 子任务 T10：m3-doctor-diagnostics

最后修改时间: 2026-12-16 12:19:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T10`、方案修订 `r1`
- 交付与验收：实现 `dotrack doctor` 全链路诊断命令（支持 `--output text|json`）及异常检出 E2E 测试，收口 M3；覆盖意图验收编号 `A11`
- 工作范围与直接依赖：
  - 可写范围：`src/DotRack.Core/Hosting/DotRackHostBuilder.cs`、`src/DotRack.Plugins/Diagnostics/**`、`src/DotRack.Plugins/Commands/Doctor*`、`src/DotRack.Host/DotRackApplication.cs`、`tests/DotRack.Plugins.Tests/Diagnostics/**`、`tests/DotRack.Host.Tests/Doctor/**`
  - 直接依赖：`T09` 已审查接受（依赖完整源管理、凭据体系与原生 `NuGet.Protocol` 插件生命周期）
- 技术方案与检查：
  1. 实现模块化诊断检查器集合（`IDoctorCheck`），执行过程**不加载任何业务插件 ALC**：
     - 环境与路径：`DOTRACK_HOME`、目录可读写性、POSIX 凭据文件权限 `0600` 核查；
     - 配置有效性：`config.json` 与当前 Profile JSON 语法及 schema 检查；
     - 源连通性：已启用 NuGet 源（可配置超时及 `--skip-network` 离线开关）可达性与认证状态检测；
     - 插件完整性：`plugins.json` 记录与磁盘目录存在性、Manifest 解析、`hostApiVersion` 兼容性、SHA-256 载荷篡改校验；
     - 索引一致性：`command-index.json` 与已启用插件 Manifest 摘要一致性及命令冲突检查；
     - 状态汇总：明确列出 `degraded` 插件及修复建议（如重新安装或卸载）。
  2. 退出码约定：全部通过或仅告警返回 `0`（或配合 `--strict` 将告警升为失败），存在严重故障项返回 `1`；支持 `--output text|json`。
  3. 检查入口：`dotnet build DotRack.sln -c Release` 与 `dotnet test DotRack.sln -c Release`（双目标全绿，含构造配置损坏/载荷篡改/索引漂移/源不可达的 E2E 检出测试），并更新 `docs/verification/20261216-dotrack-platform.md` 的 M3 验证记录。
  4. 风险：网络源探活须有严格短超时与 `CancellationToken` 支持，避免内网断网时 `doctor` 长时间卡顿。

## Handoff and reception / 交接与接收

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A10-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#14`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#28`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基于已验收 `T09` 工作区快照，含主责对 `NuGetPluginClient.DownloadPackageAsync` 路径段安全校验补强；勿执行 `git commit`/`push`，勿改 `DotRack.Abstractions` 及主责既有文档，仅更新本任务文档接收与交付章节）
- 回报位置与渠道：开工前将频道任务 `#14` 置 `in_progress` 并更新本节接收记录，完成后更新下方进展/交付章节并通过 Conflua `message_publish` 回报 `@产品`（`docs/verification/20261216-dotrack-platform.md` 由主责在 M3 整体验收阶段统一更新）
- 接收记录：2026-12-16 12:11 `开发（0SHWFCJ4W02S4）` 已接收任务 `T10`（频道 `#14`，分配编号 `A10-01`），基于已验收 `T09` 工作区快照核对 `DotRackHostBuilder` 诊断降级放行、5 类零 ALC 诊断检查器、`DoctorCommand` 退出码约定及双目标真实子进程 E2E 要求，已将频道任务 `#14` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成（无阻塞，工作区保持未提交状态供主责审查真实 diff 及收口 M3）
- 交付：
  - 宿主诊断容错放行（`src/DotRack.Core/Hosting/DotRackHostBuilder.cs`）：
    - 识别 `stage0.FirstCommandToken == "doctor"`：仅对 `doctor` 在 `LayeredConfigurationLoader.Load` 抛出 `ConfigurationFileException` 时降级构造 `Defaults + Env + CLI` 配置快照继续放行，并跳过 `_pluginHooks`（确保坏配置或漂移/冲突索引下 `dotrack doctor --output json` 仍能正常执行结构化诊断、零加载业务插件 ALC 并返回退出码 `1`，非 `doctor` 命令继续快速失败）
  - 模块化零 ALC 诊断框架与 5 类内置检查器（`src/DotRack.Plugins/Diagnostics/`，零引用 `DotRack.Core`/`Host`/`Sdk`/`System.CommandLine`）：
    - `DoctorModels.cs`、`IDoctorCheck.cs`、`DoctorRunner.cs`
    - `EnvironmentAndPathsDoctorCheck.cs`：核查 `Home`/`Config`/`Data`/`Cache`/`Plugins` 目录可读写性，通过 `IFilePermissionProvider` 核查 `<ConfigDir>/credentials.json` POSIX `0600` 权限（过宽报 `Warn` 并附 `chmod 600` 建议）
    - `ConfigurationDoctorCheck.cs`：检测 `<ConfigDir>/config.json` 与当前激活 Profile JSON 语法、根对象与 `activeProfile` 合法性
    - `SourcesDoctorCheck.cs`：只读核查 `<ConfigDir>/sources.json`（含 `secretRef` 零明文校验）、opt-in `--nuget-config`、本地目录可读性，以及基于 `AuthenticatedSourceRepositoryFactory` 的 HTTP(S) 短超时探活（默认 `5s`、联动 `CancellationToken`、`--skip-network` 跳过、`401`/`403` 给出凭据指引且零密钥泄露）
    - `PluginsIntegrityDoctorCheck.cs`：校验 `<DataDir>/plugins.json`、安装目录、Manifest Schema v1、`HostApiVersion`、`TargetFrameworkSelector`、SHA-256 载荷完整性（`Installed` 仅算 `dotrack/**`，`Linked` 排除 5 白名单 DLL），明确汇总 `degraded` 插件及 `plugin install`/`--no-plugin plugin uninstall` 修复指引
    - `CommandIndexDoctorCheck.cs`：核查 `<DataDir>/command-index.json` 与已启用健康插件 Manifest 一致性，检出缺失、漂移、孤儿路由、保留宿主命令冲突与跨插件顶层命令冲突
  - 内置 `doctor` 命令与宿主无条件挂载：
    - `src/DotRack.Plugins/Commands/DoctorCommand.cs`：支持 `--skip-network`、`--strict`、`--timeout <seconds>`（`<1` 返 `2`）、`--nuget-config <path>`、`--output text|json`（退出码 `0`/`1`/`2`/`130`）
    - `src/DotRack.Host/DotRackApplication.cs`：无条件注册 `DoctorRunner` 与 `DoctorCommand`（`--no-plugin` 下可用）
  - 双目标单元测试与真实子进程 E2E：
    - `tests/DotRack.Plugins.Tests/Diagnostics/DoctorDiagnosticsTests.cs`（4 条单测 × `net8.0`/`net10.0`，覆盖 5 类检查器、`--strict`、`--skip-network`、POSIX `0600` 告警、loopback HTTP `200`/`401`/超时与零密钥泄露、零 `PluginLoadContext` 加载断言）
    - `tests/DotRack.Host.Tests/Doctor/DoctorE2ETests.cs`（4 条真实 `dotnet DotRack.Host.dll` 子进程 E2E × `net8.0`/`net10.0`，覆盖健康环境、损坏 `config.json` 输出 JSON 返 `1`、篡改插件 SHA-256 检出、漂移 `command-index.json` 检出、不可达/401 loopback 源检出与 `--skip-network` 跳过、`degraded` 插件检出）
- 版本和证据：
  - 基于已验收 `T09` 工作区快照（工作区未提交，供主责审查真实 diff）
- 检查和验收：
  - `dotnet build DotRack.sln -c Release`：通过，**0 Warning(s) / 0 Error(s)**（全 9 项目 × `net8.0`/`net10.0`）
  - `dotnet test DotRack.sln -c Release --no-build`：全绿 **372/372**（0 Failed / 0 Skipped）：
    - `DotRack.Abstractions.Tests`：`net8.0` 57/57、`net10.0` 57/57
    - `DotRack.Core.Tests`：`net8.0` 60/60、`net10.0` 60/60
    - `DotRack.Plugins.Tests`：`net8.0` 55/55、`net10.0` 55/55（含新增 `Diagnostics` 4/4 × 2 及 `PluginRuntimeBoundaryTests`）
    - `DotRack.Host.Tests`：`net8.0` 14/14、`net10.0` 14/14（含新增 `DoctorE2ETests` 4/4 × 2）
  - `dotnet pack DotRack.sln -c Release --no-build -o <temp>`：通过（退出码 `0`，仅产出 5 个主包 `DotRack.{Abstractions,Core,Host,Plugins,Sdk}.0.1.0.nupkg`，无假插件混入，临时目录已清理）
  - `tests/TestPlugins/` 残留检查：`bin`/`obj` 目录数 = `0`
- 风险与未完成项：无（M3 验证文档 `docs/verification/20261216-dotrack-platform.md` 按交接约定留待主责整体验收统一更新）。
