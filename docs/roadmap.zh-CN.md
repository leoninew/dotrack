[English](roadmap.md) | 简体中文

# Dotrack 范围边界与演进路线图

状态：**M1–M4 全部里程碑已实现并通过双目标验收（`net8.0;net10.0`）**

目标仓库：`<workspace>/dotrack`（默认分支 `develop`）

## 1. 产品定位与已确认决策

Dotrack 是基于现代 .NET 构建的模块化、插件化 CLI 平台底座，提供统一的命令行宿主、声明式命令开发 SDK、原生 NuGet（含公有与私有源）插件分发与隔离加载运行时，以及分层配置与诊断能力。

已确认的核心决策：

| 决策项 | 结论 | 说明 |
| --- | --- | --- |
| 名称与命令入口 | `Dotrack` / `dotrack` | 仓库名 `dotrack`，命名空间与 NuGet 包前缀 `Dotrack.*` |
| 技术路线 | 现代 .NET 进程内插件架构 | 原生 `AssemblyLoadContext` + `AssemblyDependencyResolver`，不再依赖外部 `dotnet` SDK 子进程或虚拟 `Plugin.csproj` |
| 目标框架 | **同时支持 .NET 8 LTS 与 .NET 10 LTS**（`net8.0;net10.0`） | 计划对核心库、SDK、运行时及全局工具提供 `net8.0;net10.0` 多目标支持；构建环境使用 .NET 10 SDK（见 `global.json`） |
| 分发源 | NuGet 源（含公有源与私有源）+ 本地目录源 + 离线 `.nupkg` | 基于 `NuGet.Protocol` 原生客户端，支持私有源认证 |
| 业务插件边界 | 不包含任何业务插件 | 本仓库仅承载底座、`tests/` 契约测试假插件及 `samples/` 最小示例 |
| 敏感配置脱敏 | **降低优先级** | 从 M1 移至 M4 / 后续增强，不阻塞核心配置与插件能力交付 |

## 2. 范围边界

### 2.1 纳入范围（In-Scope，已全部实现）

1. **纯契约与插件打包 SDK（`Dotrack.Abstractions`、`Dotrack.Sdk`）**
   - 公共契约彻底隐藏底层命令行解析库，保持极简稳定并遵循 SemVer。
   - 显式插件入口（如 `IDotrackPlugin` / `Configure(IPluginBuilder)`），直接传入 `IConfiguration`、`IServiceCollection` 与宿主上下文，禁止在插件注册阶段提前 `BuildServiceProvider()`。
   - 命令执行上下文提供 `CancellationToken`、严格分离的 `stdout`/`stderr`、结构化输出抽象与标准退出码。
   - `Dotrack.Sdk` 内置 MSBuild `.props`/`.targets`：`dotnet pack` 自动生成标准插件清单 `dotrack-plugin.json`（声明 `id`、`version`、`hostApiVersion`、`entry`、`commands` 摘要、`checksum` 等），并自动打包 `.deps.json` 及完整运行时/原生资产（自动排除宿主共享契约），无需手写 `.nuspec` 或复制 MSBuild Hack。

2. **命令引擎（`Dotrack.Core`）**
   - 声明式命令、参数与选项建模，支持强类型转换（数值、枚举、路径、集合、默认值、必填）与显式位置顺序 `Order`。
   - 启动/注册期重名命令与选项冲突检测；父命令不带子命令执行时默认展示帮助。
   - 统一错误处理与标准退出码：`0` 成功、`1` 运行期错误、`2` 参数/用法校验错误、`130` 中断取消（Ctrl+C）。
   - `stdout` 仅输出业务结果（支持 `--output text|json`），`stderr` 输出日志与进度。

3. **原生 NuGet 插件管理与隔离运行时（`Dotrack.Plugins`）**
   - 去虚拟 `.csproj` 与 `dotnet` 子进程，使用 `NuGet.Protocol` 原生实现包搜索、SemVer2（含 prerelease）解析、下载与校验。
   - 私有 NuGet 源支持：V3/V2 Feed、本地目录源、离线 `.nupkg`；支持 Basic / PAT / API Key / 环境变量注入与标准 `nuget.config` 兼容；提供 `source add/remove/list/enable/disable`。
   - 独立注册表（`plugins.json`）+ 版本化隔离目录（`<home>/plugins/<id>/<version>/`），安装与升级走原子事务（临时目录解压校验 → 检查 Manifest 与 `hostApiVersion` → 原子激活，失败自动回滚）。
   - 基于 `AssemblyLoadContext` + `AssemblyDependencyResolver`（解析插件自身 `.deps.json`）实现依赖隔离，解决 Refit、源生成器及原生依赖加载问题。
   - 命令索引缓存 + 按需懒加载：`help`/`version`/`config`/`source`/`plugin`/`doctor` 不加载任何业务插件；执行具体业务命令时仅加载命中的单个插件。
   - 单插件故障隔离（标记 `degraded` 并给出明确提示，不阻断宿主及卸载命令）；提供 `plugin link` / `unlink` 支持本地构建目录直连调试。

4. **宿主应用与可复用底座（`Dotrack.Host`）**
   - 发布为 `dotnet tool`（命令 `dotrack`），同时允许外部团队引用 `Dotrack.*` NuGet 包快速构建自定义白标宿主。
   - 用户主目录与程序集文件名解耦，遵循平台目录规范并支持 `DOTRACK_HOME` 环境变量显式覆盖。
   - 分层配置（默认配置 → 环境配置 → 用户配置/Profile → 环境变量），支持多 Profile 与 `config get/set/unset/list/reset/path`（支持 `--show-source`）。
   - 内置命令：`version`、`config`、`source`、`plugin`、`doctor`，以及在插件加载前生效的全局开关 `--no-plugin`（及对应环境变量）。

5. **自动化验证体系（`tests/`、`samples/`）**
   - 核心组件面向接口、消除静态全局耦合（如不直接依赖 `Assembly.GetEntryAssembly()`）。
   - 覆盖单元测试、集成测试与端到端契约测试（测试用假插件置于 `tests/`，不随主包发布）。

### 2.2 明确排除（Non-Goals）

- 不内置或维护任何具体业务插件（数据库、打包、发布、ERP 元数据等由独立仓库实现）。
- 不构建 Web 插件市场、远程配置中心或服务端控制面。
- 不实现跨语言进程外插件协议（专注 .NET 进程内体验）。
- 首期不做后台静默自更新与 OS 级进程沙箱。

## 3. 分阶段演进路线图

### M1：契约、命令引擎与宿主骨架（已完成）

**目标**：建立可编译、可测试、双目标（`net8.0;net10.0`）的 5 项目分层骨架，跑通宿主内置命令与执行规范。

- 搭建分层解决方案：`Dotrack.Abstractions`、`Dotrack.Core`、`Dotrack.Sdk`、`Dotrack.Plugins`、`Dotrack.Host` 及对应测试项目，接入 `Directory.Packages.props` 中央包管理。
- 完成 `Dotrack.Abstractions` 核心契约与 `Dotrack.Core` 命令引擎（强类型绑定、显式参数序、校验、冲突检测、父命令默认帮助、`CancellationToken`、退出码、`stdout`/`stderr` 分离与 `text|json` 输出）。
- 完成 `Dotrack.Host` 骨架：`DOTRACK_HOME` 路径解析、多 Profile 分层配置、`config get/set/unset/list/reset/path`、`version`、启动前早解析 `--no-plugin`。
- **验收标准**：`dotnet build` 与 `dotnet test` 在 `net8.0` 与 `net10.0` 双目标全绿；命令非零退出码与 `Ctrl+C`（130）真实传播至进程退出码；`--output json` 可被管道干净解析（无日志混入 stdout）。

### M2：隔离运行时与 SDK 自动打包闭环（已完成）

**目标**：在不联网前提下打通“开发插件 → `dotnet pack` → 本地安装/直连 → 懒加载执行 → 故障隔离”完整闭环。

- 定稿 `dotrack-plugin.json` Manifest 规范与 `hostApiVersion` 兼容校验规则。
- 实现 `Dotrack.Sdk` 自动 MSBuild `.props/.targets`：构建/打包时生成 Manifest 并收集 `.deps.json` 及运行时/原生依赖（排除宿主共享契约）。
- 实现 `Dotrack.Plugins` 核心运行时：注册表 `plugins.json`、版本化插件目录、命令索引缓存、原生 `AssemblyLoadContext` + `AssemblyDependencyResolver` 按需懒加载、单插件异常降级隔离。
- 实现 `plugin link / unlink / list / info / enable / disable` 及本地 `.nupkg` 离线安装。
- **验收标准**：端到端测试覆盖：① 普通插件与含复杂第三方依赖（如 `Refit` 或独立版本依赖）插件正常隔离运行且不与宿主冲突；② 运行 `--help`/`version`/`config` 时零插件被加载；③ 损坏插件或 API 版本不兼容插件被拦截/降级，不影响 `plugin uninstall` 与其他正常插件；④ `net8.0` 与 `net10.0` 宿主均可加载匹配目标的插件包。

### M3：原生 NuGet 客户端与私有源全生命周期（已完成）

**目标**：打通公有与私有 NuGet 源的认证、查询、原子安装/升级/回滚与系统自检。

- 实现 `source add / remove / list / enable / disable` 及私有源认证方案（Basic / PAT / API Key / 环境变量 / `nuget.config` 兼容）。
- 基于 `NuGet.Protocol` 实现原子化 `plugin install / upgrade / uninstall`（完整 SemVer2 与 prerelease 支持、校验和验证、失败自动回滚不留脏状态、缓存控制）。
- 实现 `doctor` 诊断命令（校验 `DOTRACK_HOME`、配置有效性、已配置源连通性、已安装插件完整性、索引一致性与加载状态）。
- **验收标准**：在本地目录源与本地私有 NuGet 服务（如 BaGet 容器）上通过端到端自动化集成测试，覆盖认证失败报错、prerelease 安装、版本升级、安装中断/校验失败回滚及 `doctor` 异常检出。

### M4：开发者体验、低优先级增强与发布基线（已完成）

**目标**：完善开发体验、低优先级产品化能力与打包发布流程，达到首个对外可用版本标准。

- Shell 自动补全（PowerShell / Bash / Zsh）。
- 插件项目脚手架（`dotnet new` 模板或 `dotrack plugin init`）与 `samples/` 下的最小插件 + 自定义白标宿主示例。
- **低优先级增强**：配置敏感项脱敏展示（如 token/password/secret 默认掩码与明文查看开关）。
- 完整活文档（架构说明、插件开发手册、私有源配置与运维指南）与打包/发布脚本或 CI 流水线。
- **验收标准**：全新环境按文档可在 5 分钟内完成 `dotnet tool` 安装宿主、创建并打包插件、推至私有源并在宿主打通安装执行；全套双目标测试通过。

## 4. 已拍板并落地的核心技术决策

以下原 M1 开工前待拍板技术细节均已在 [docs/architecture.zh-CN.md](architecture.zh-CN.md) 中定稿并随 M1–M4 实现落地：

1. **底层解析库选型**：选定 `System.CommandLine` 2.0 GA 并严格内封于 `Dotrack.Core`（`Dotrack.Abstractions` 与 `Dotrack.Core` 公开 API 均由反射单测锁定零泄露）。
2. **宿主共享契约边界**：严格限定 5 个共享程序集白名单（`Dotrack.Abstractions`、`Microsoft.Extensions.{DI,Configuration,Logging}.Abstractions`、`Microsoft.Extensions.Primitives`，基线 `8.0.x`）。
3. **私有源凭据存储策略**：实现 5 级跨平台凭据解析链（`--password-stdin`/`--password-env` > 约定环境变量 > `secretRef: env:<VAR>` > Windows DPAPI / Keyring / 显式 POSIX `0600` > opt-in `nuget.config`）。
4. **插件包内目录布局规范**：定稿 `dotrack-plugin.json` Schema v1 + `dotrack/<tfm>/` 双目标载荷布局（含 `.deps.json` 与 `runtimes/`）并由 `Dotrack.Sdk` 自动打包与静态扫描校验。
