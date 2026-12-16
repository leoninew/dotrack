# DotRack

基于现代 .NET（支持 .NET 8 LTS 与 .NET 10 LTS）构建的模块化、插件化 CLI 平台底座。

DotRack 提供统一的命令行宿主、声明式命令开发 SDK、原生 NuGet（含公有与私有源）插件分发与隔离加载运行时，以及分层配置与诊断能力；本身不包含具体业务插件，专注于为内部工程效能工具与第三方命令行插件提供稳定、可扩展的承载基座。

## 文档索引

- [架构设计](docs/architecture.md)
- [范围边界与演进路线图](docs/roadmap.md)
- [前代原型复盘（devcloud-cli / pomelo-cli）](docs/background-audit.md)
- [仓库开发约定](AGENTS.md)

## 规划中的仓库结构

- `src/`：核心契约与打包 SDK、命令引擎、原生 NuGet 插件运行时与宿主应用
- `tests/`：单元测试、集成测试与端到端插件契约测试（测试用假插件不随发行包发布）
- `samples/`：供参考与验证的最小插件与自定义白标宿主示例
- `docs/`：架构设计、范围边界与演进路线图、SpecFlow 变更记录

## 环境要求

- 构建环境：.NET 10 SDK（见 `global.json`，用于构建 `net8.0;net10.0` 多目标）
- 运行目标：.NET 8 LTS / .NET 10 LTS

## 当前状态

- **M1（已完成并验收通过）**：双目标（`net8.0;net10.0`）5 项目与 4 测试项目解决方案、`DotRack.Abstractions` 纯契约、`DotRack.Core` 命令引擎（内封 `System.CommandLine` 2.0）、跨平台 `IHostPaths` 与 5 层多 Profile 分层配置、内置 `version`/`config` 命令、`DotRack.Host` 极薄工具入口（`--no-plugin` 早解析与信号→`130` 退出码）。
- **M2（已完成并验收通过）**：`dotrack-plugin.json` Schema v1 与校验、`DotRack.Sdk` 自动 MSBuild 打包与 `MetadataLoadContext` 只读静态扫描 Task、原生 `PluginLoadContext`（5 白名单 + `AssemblyDependencyResolver`）按需懒加载与 `degraded` 故障隔离、离线 `.nupkg` 原子安装回滚与内置 `plugin` 管理命令家族（`install`/`link`/`unlink`/`list`/`info`/`enable`/`disable`/`uninstall`）。
- **M3（已完成并验收通过）**：私有 NuGet 源管理（`<ConfigDir>/sources.json`、`source` 6 命令）、5 级跨平台凭据体系（DPAPI/Keyring/POSIX `0600` 告警/opt-in `nuget.config` `%ENV%` 展开与 Basic/PAT/API Key/Bearer 认证）、原生 `NuGet.Protocol` 远程与本地目录源插件安装/升级/回滚/卸载清理，以及零 ALC 加载的 `dotrack doctor` 全链路系统自检（372/372 双目标全绿、5 主包零警告，详见 `docs/verification/20261216-dotrack-platform.md`）。
- **M4（计划中）**：Shell 自动补全、插件脚手架、配置敏感项脱敏、`samples/` 最小插件与自定义白标宿主示例、活文档与打包发布基线。
