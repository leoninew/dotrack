[English](AGENTS.md) | 简体中文

# Dotrack Repository Agent Instructions

## 项目定位

Dotrack 是基于现代 .NET（双 LTS：`net8.0` 与 `net10.0`）的模块化、插件化 CLI 平台底座，包含契约与打包 SDK、命令引擎、原生 NuGet（含公有/私有源）插件运行时和宿主应用。本仓库不包含任何业务插件。

开工前优先阅读：
1. [README.zh-CN.md](README.zh-CN.md)
2. [docs/roadmap.zh-CN.md](docs/roadmap.zh-CN.md)（已确认范围边界与 M1–M4 路线图）
3. [docs/background-audit.zh-CN.md](docs/background-audit.zh-CN.md)（两代归档原型根因复盘，避免重蹈覆辙）

## 架构硬约束

- **双目标框架支持**：核心库、SDK、运行时与工具均需兼顾 `net8.0` 与 `net10.0`，验证时两套目标均需通过。
- **契约纯粹性**：`Dotrack.Abstractions` 禁止泄露底层命令行解析库类型，也不混入无关通用工具类。
- **禁止外部 SDK 子进程与虚拟 csproj**：插件安装、升级、卸载、列举必须通过原生 `NuGet.Protocol` 与自有注册表/目录管理实现，不通过 `Process.Start("dotnet", ...)` 操纵虚拟 `.csproj`。
- **禁止提前构建 DI 容器**：插件注册入口显式接收 `IConfiguration`、`IServiceCollection` 等上下文，严禁在注册阶段克隆或提前 `BuildServiceProvider()`。
- **原生依赖隔离**：使用 .NET 原生 `AssemblyLoadContext` + `AssemblyDependencyResolver`（读取插件 `.deps.json`）加载插件，严格控制宿主共享契约白名单。
- **标准流与退出码规范**：`stdout` 仅输出业务结果（支持 `--output text|json`），日志与诊断一律走 `stderr`；进程必须准确传播命令退出码（`0` 成功、`1` 运行错误、`2` 用法校验错误、`130` 取消中断）。
- **无静态全局耦合**：核心路径、配置与加载器必须可注入抽象，禁止硬编码 `Assembly.GetEntryAssembly()` 导致不可测试或改名破坏用户目录。
- **中央包管理与严格编译**：统一在 `Directory.Packages.props` 管理 NuGet 版本；遵守 `Directory.Build.props` 中的 `Nullable=enable` 与 `TreatWarningsAsErrors=true`。

## 工程与文档约定

- 新代码变更须同步维护对应单元测试与契约测试；测试用假插件仅放在 `tests/`，不随主包发布。
- 文档中的命令与脚本示例统一使用 Bash 语法和 `bash` 代码块；Windows 路径使用正斜线。
- 严格区分已实现与计划中的能力；文档与代码冲突时以代码为准并同步更新文档。
- 验证基线：`dotnet build Dotrack.sln` 与 `dotnet test Dotrack.sln`（覆盖全部目标框架）。
