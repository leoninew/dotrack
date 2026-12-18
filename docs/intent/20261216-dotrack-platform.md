# Intent / 意图：dotrack-platform

最后修改时间: 2026-12-16 10:15:00

## Review status / 审查状态

Accepted

## Background and goals / 背景与目标

- 构建基于现代 .NET（双 LTS：`net8.0` 与 `net10.0`）的模块化、插件化 CLI 平台底座 `Dotrack`（命令入口 `dotrack`，命名空间与 NuGet 前缀 `Dotrack.*`）。
- 彻底根治两代归档原型（`devcloud-cli` / `pomelo-cli`，见 `docs/background-audit.md`）暴露的架构顽疾：弃用虚拟 `Plugin.csproj` 与 `dotnet` 子进程，改用 `NuGet.Protocol` 原生客户端；弃用 `PreferSharedTypes=true` 与提前 `BuildServiceProvider()`，改用原生 `AssemblyLoadContext` + `AssemblyDependencyResolver` 与显式最小共享白名单；通过 `Dotrack.Sdk` 自动打包 `.deps.json` 与 `runtimes/` 解决 `Refit` 等复杂依赖；严格传播 `0/1/2/130` 退出码并隔离 `stdout`/`stderr`。
- 能力对等要求：在零底层解析库契约泄露的前提下，100% 覆盖 `devcloud-cli` 既有 12 个业务插件使用的全部命令建模与参数能力（多级 `Command<TParent>`、多值位置尾参、`-O`/`-o` 大小写区分、`-pv`/`-fv`/`-sv` 多字母短别名、重复多值选项、`DataAnnotations` + `IValidatableObject`、DI 注入），并全面增强强类型绑定、位置序、取消中断与自动补全。

## Scope / 范围

- **纳入范围（M1–M4）**：
  - M1：双目标 5 项目分层骨架（`Dotrack.Abstractions` / `Dotrack.Core` / `Dotrack.Sdk` / `Dotrack.Plugins` / `Dotrack.Host`）+ 测试基线、命令引擎、多 Profile 分层配置、`version`/`config` 内置命令与 Stage 0 早解析 `--no-plugin`。
  - M2：`dotrack-plugin.json` Manifest 规范、`Dotrack.Sdk` 自动 MSBuild 打包与只读静态扫描、原生 ALC 隔离运行时、命令索引按需懒加载、单插件降级隔离、`plugin link/unlink/list/info/enable/disable` 与本地 `.nupkg` 离线安装。
  - M3：`source` 私有源管理（V3/V2/本地目录源、Basic/PAT/API Key/Bearer、跨平台凭据与 `nuget.config` 兼容）、基于 `NuGet.Protocol` 的原子 `plugin install/upgrade/uninstall`（含 SemVer2/prerelease/回滚）与 `doctor` 全链路诊断。
  - M4：Shell 自动补全（PowerShell/Bash/Zsh）、插件脚手架、配置敏感项脱敏（低优先级）、`samples/` 示例（最小插件 + 白标宿主）、活文档与发布基线。
- **明确排除（Non-Goals）**：不内置任何具体业务插件；不构建 Web 插件市场、远程配置中心或服务端控制面；不做跨语言进程外插件协议；首期不做静默自更新与 OS 级进程沙箱；不将 `devcloud-cli` 业务辅助类（`Graphic/*`、`IO/*`）混入契约底座。

## Acceptance criteria / 验收标准

- **A01（M1 工程与双目标基线）**：`global.json` 修正为合法 SDK 版本（`10.0.100`），5 个核心项目与 4 个测试项目纳入 `Dotrack.sln`，`dotnet build Dotrack.sln` 在 `net8.0` 与 `net10.0` 均 0 Warning / 0 Error。
- **A02（M1 契约纯粹性）**：`Dotrack.Abstractions.Tests` 反射断言通过，`Dotrack.Abstractions` 零引用 `System.CommandLine`、`NuGet.*` 及宿主内部程序集，仅依赖 `8.0.x` 抽象下界。
- **A03（M1 命令引擎与能力对等）**：强类型绑定、显式 `Order` 校验、重名与选项冲突检测、父命令默认帮助、`DataAnnotations`+`IValidatableObject` 精准归因、`-O`/`-o` 大小写区分、`-pv` 多字母短别名、`AllowMultipleArgumentsPerToken=false` 与全局 `--output` 子命令局部遮蔽全部单测通过。
- **A04（M1 路径与分层配置）**：`IHostPaths`（`DOTRACK_HOME` 覆写与各 OS 规范目录，零 `EntryAssembly` 耦合）、5 层配置合并与 `--show-source` 溯源、内置 `version` 与 `config get/set/unset/list/reset/path` 全部单测通过。
- **A05（M1 真实子进程 E2E 门禁）**：在 `net8.0` 与 `net10.0` 双目标真实子进程中验证退出码 `0`/`1`/`2`/`130` 真实传播、`--output json` 管道纯净度（开启 `--verbose` 仅输出至 `stderr`）以及 `--no-plugin`/`DOTRACK_NO_PLUGIN=1` 早解析零触发插件加载器。
- **A06（M2 SDK 自动打包）**：测试插件引入 `Dotrack.Sdk` 执行 `dotnet pack` 自动生成 `dotrack-plugin.json` 与 `dotrack/<tfm>/`（含 `.deps.json`、`runtimes/`，排除 5 白名单 DLL），声明 `PackageType=DotrackPlugin`，零 `NU5100`/`NU5128` 警告。
- **A07（M2 ALC 隔离与按需懒加载）**：普通插件及含 `Refit`/独立版本依赖的假插件在双目标宿主隔离运行无冲突；执行 `--help`/`version`/`config` 时零插件被加载；损坏、篡改或 API 不兼容插件被拦截/降级为 `degraded`，不影响 `plugin uninstall` 与其他健康插件。
- **A08（M2 本地闭环）**：不联网跑通“打包 → 本地 `.nupkg` 离线安装或 `plugin link` 直连 → 懒加载执行 → 启停/降级/卸载”双目标端到端测试。
- **A09（M3 私有源与凭据策略）**：`source add/remove/list/enable/disable` 通过单测/集成测试，验证 `sources.json` 零明文存储、5 级凭据优先级、Basic/PAT/API Key/Bearer 认证与 `nuget.config` 兼容。
- **A10（M3 原生 NuGet 生命周期）**：在本地目录源与本地私有 NuGet 服务（BaGet）上通过 E2E 集成测试，覆盖认证失败报错、SemVer2 prerelease 安装、版本升级与中断/校验失败原子回滚。
- **A11（M3 系统自检）**：`dotrack doctor`（`text|json`）准确检出 `DOTRACK_HOME`、配置错误、源不可达、载荷篡改、索引不一致与降级插件状态。
- **A12（M4 开发者体验与低优先级增强）**：PowerShell/Bash/Zsh 自动补全、插件脚手架、配置敏感项默认掩码与明文查看开关、`samples/MinimalPlugin` 及 `samples/WhiteLabelHost` 验证通过。
- **A13（M4 活文档与发布基线）**：补齐插件开发与运维文档及打包发布基线；全新环境按文档 5 分钟内完成 `dotnet tool` 安装宿主、创建打包插件、推送私有源并安装执行；全套双目标测试通过。

## Workload and decomposition / 工作量与拆分

- 本项目横跨 4 个里程碑（M1–M4）与 5 个核心项目，工作量较大且存在严格前置依赖（契约 → 引擎/配置 → 宿主骨架 → SDK/Manifest → ALC 隔离运行时 → 原生 NuGet 私有源 → DX 与发布）。
- 按阶段建立 4 组里程碑任务，共拆分为 **12 个独立可交付、可审查的子任务（`T01`–`T12`）**，同步登记在 `docs/plan/20261216-dotrack-platform.md` 与 Conflua 频道 `0SHW8F4Q402JV` 任务树中。
- 同阶段内涉及同一 `.csproj` 或共享目录修改的子任务采用显式串行依赖避免并发写冲突。

## Questions and decisions / 未决问题与决定

1. **底层解析库**：选定 `System.CommandLine` 2.0 稳定版，封装于 `Dotrack.Core` 内部；强制校正解析/校验错误退出码为 `2`、取消中断为 `130`；经 `devcloud-cli` 12 个业务插件源码实证评估 100% 能力对等（频道 `0SHW8F4Q402JV` 消息 `#6`、`#7` 确认）。
2. **全局 `--output` 防冲突**：宿主全局选项不占单字母短别名，同时提供 `--output`/`--output-format` 与 `DOTRACK_OUTPUT`，并允许子命令局部 `--output` 优先遮蔽（消息 `#6`、`#7` 确认）。
3. **ALC 共享白名单**：严格限定 5 个程序集（`Dotrack.Abstractions`、`Microsoft.Extensions.DependencyInjection.Abstractions`、`Microsoft.Extensions.Configuration.Abstractions`、`Microsoft.Extensions.Logging.Abstractions`、`Microsoft.Extensions.Primitives`）；契约层锁定 `8.0.x` 下界（消息 `#2`、`#5` 确认）。
4. **私有源凭据策略**：`sources.json` 禁存明文，按 5 级优先级解析，优先环境变量与 `env:` 引用，本机存储采用 DPAPI / OS Keyring（无头环境显式确认后写 `0600` 独立凭据文件），兼容 `nuget.config`（消息 `#2`、`#5` 确认）。
5. **插件 `.nupkg` 布局**：采用 `dotrack/<tfm>/` + `<PackageType>DotrackPlugin</PackageType>` 替代 `lib/<tfm>/`，配合 `Dotrack.Sdk` 只读 `MetadataLoadContext` 静态扫描自动生成 `dotrack-plugin.json`（消息 `#2`、`#5` 确认）。
6. **路径与白标复用**：未设 `DOTRACK_HOME` 时遵循各 OS 平台目录规范；可复用宿主构建器与内置命令下沉至 `Dotrack.Core` / `Dotrack.Plugins`，`Dotrack.Host` 保持极薄 `dotnet tool` 入口；M1 首步修正 `global.json` 为 `10.0.100`（消息 `#3`、`#5` 确认）。

## Risks and review / 风险与审查记录

- **风险 1**：`System.CommandLine` 2.0 GA 具体 API 签名与 `AllowMultipleArgumentsPerToken`、多字母短别名 `-pv` 的边界行为须在 `T02` 实测验证并加单测锁死。
- **风险 2**：双目标真实子进程 `Ctrl+C`（Windows Console Ctrl Event vs Unix SIGINT）在 CI 无控制台句柄环境下可能受限于终端模拟方式，需在 `T04` 同时覆盖进程内信号取消与平台可控中断测试。
- **风险 3**：M2 `MetadataLoadContext` MSBuild Task 跨多目标构建与 `CentralPackageTransitivePinningEnabled=true` 的交互须在 `T05` 验证打包产物纯净度。
- **审查记录**：范围与路线图由用户于 `channelId:0SHW8F4Q402JV` 消息 `#1` 确认基线（提交 `c0f28a9`）；架构决策 2–5 于消息 `#5` 确认；决策 1（`devcloud-cli` 对等评估与全局 `--output` 修订）与 SpecFlow 拆分指令于消息 `#7` 确认采纳。本意图文档状态定为 `Accepted`。
