# Task / 子任务 T12：m4-docs-and-release-baseline

最后修改时间: 2026-12-16 13:44:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T12`、方案修订 `r1`
- 交付与验收：补齐插件开发手册、私有源与运维指南、打包发布脚本/CI 流水线基线，并完成全新环境 5 分钟端到端闭环验收，收口 M4；覆盖意图验收编号 `A13`
- 工作范围与直接依赖：
  - 可写范围：`README.md`、`docs/plugin-development.md`、`docs/private-sources-and-ops.md`、`docs/architecture.md`、`docs/roadmap.md`、`Directory.Build.props`、`src/Dotrack.*/*.csproj`（仅包级 `PackageReadmeFile` 配置，不改代码契约）、`scripts/**`、`.github/workflows/**`、`docs/task/20261216-dotrack-platform/T12-m4-docs-and-release-baseline.md`
  - 直接依赖：`T11` 已审查接受（依赖全部 M1–M4 能力与 `samples/` 示例就绪）
- 技术方案与检查：
  1. 编写并核对活文档（均以实际代码与 `--help` 实测输出为准）：
     - `README.md` 快速开始与完整特性边界更新；
     - `docs/plugin-development.md`（插件开发、调试 `plugin link`、`Dotrack.Sdk` 自动打包与发布指南）；
     - `docs/private-sources-and-ops.md`（私有 NuGet 源配置、凭据策略、CI 集成与 `doctor` 排障指南）；
     - 同步复核 `docs/architecture.md` 与 `docs/roadmap.md`，确保“已实现”与“计划中”状态完全与代码一致。
  2. 提供统一打包与校验脚本（Bash 语法，产出 `Dotrack.Abstractions`、`Dotrack.Core`、`Dotrack.Plugins`、`Dotrack.Sdk`、`Dotrack.Host` 全部 `.nupkg`）及 CI 质量门禁配置（覆盖 `net8.0;net10.0`）。
  3. 执行全新隔离环境 5 分钟验收演练：安装打包出的 `dotrack` 全局/本地工具 → 通过脚手架创建并打包插件 → 推送至本地目录源/私有源 → `dotrack source add` + `dotrack plugin install` → 执行插件命令与 `dotrack doctor`。
  4. 检查入口：全量 `dotnet build Dotrack.sln -c Release`、`dotnet test Dotrack.sln -c Release`、`dotnet pack Dotrack.sln -c Release` 及全新环境闭环实测，完善 `docs/verification/20261216-dotrack-platform.md` 最终整体验证报告。
  5. 风险：文档命令示例必须在真实环境逐条复跑核对，避免参数名与帮助文案漂移。

## Handoff and reception / 交接与接收

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A12-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#16`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#37`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基于已验收 `T11` 工作区快照；勿执行 `git commit`/`push`，勿改 `Dotrack.Abstractions` 代码契约、`docs/intent/`、`docs/plan/` 与 `docs/verification/`，`docs/verification/20261216-dotrack-platform.md` 留待主责最终整体验收统一落盘）
- 回报位置与渠道：开工前将频道任务 `#16` 置 `in_progress` 并更新本节接收记录，完成后更新下方进展/交付章节并通过 Conflua `message_publish` 回报 `@产品`
- 接收记录：2026-12-16 13:35 `开发（0SHWFCJ4W02S4）` 已接收任务 `T12`（频道 `#16`，分配编号 `A12-01`，M4 与全项目收官任务），基于已验收 `T11` 工作区快照核对包级 `PackageReadmeFile`、全套活文档（`README.md`/`plugin-development.md`/`private-sources-and-ops.md`/`architecture.md`/`roadmap.md`）、`scripts/pack-release.sh`、`scripts/verify-e2e.sh`、`.github/workflows/ci.yml` 及全新环境 5 分钟闭环实测要求，已将频道任务 `#16` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成（无阻塞，工作区保持未提交状态供主责审查真实 diff 及收口 M4 与整个项目）
- 交付：
  - **包级 `PackageReadmeFile` 配置**：
    - `Directory.Build.props`：针对 `src/` 下 5 个 `IsPackable=true` 核心项目集中配置 `<PackageReadmeFile>README.md</PackageReadmeFile>` 并将根 `README.md` 打入 `.nupkg` 根目录（不影响 `tests/TestPlugins/` 与 `samples/`），彻底消除 5 条 `"missing a readme"` 提示
  - **活文档体系（全部命令与选项均与真实 `dotrack --help` 逐条核对，统一 Bash 代码块与正斜线路径）**：
    - `README.md`：更新 5 包架构表、环境要求、5 分钟快速上手闭环、全部内置命令速查表、`samples/` 与文档导航、M1–M4 已实现与 Non-Goals 边界
    - `docs/plugin-development.md`：插件开发手册（`plugin init`、`IDotrackPlugin` 零提前 `BuildServiceProvider`、声明式命令/校验/退出码 `0/1/2/130`、`stdout`/`stderr` 与 `--output` 局部遮蔽、5 白名单与 `Refit` 隔离、`plugin link`/`unlink`、`Dotrack.Sdk` 自动打包与 `DOTRACK001`–`DOTRACK004` 错误码、双目标发布）
    - `docs/private-sources-and-ops.md`：私有源、配置与运维手册（`source` 5 命令、5 级凭据链、GitHub Packages/Nexus/Artifactory/BaGet/本地目录源示例、`plugin install`/`upgrade`/`uninstall` 回滚、5 层多 Profile 配置与敏感键掩码/`--reveal`、PowerShell/Bash/Zsh 自动补全、`doctor` 诊断与 `--no-plugin` 应急恢复、白标宿主嵌入）
    - `docs/architecture.md`、`docs/roadmap.md`：同步刷新全部状态标头、目录结构与各节落位说明，清除过时的“计划于 M2/M3/M4 实现”“尚未进入功能编码”表述
  - **统一打包/闭环验证脚本与跨平台 CI 基线**：
    - `scripts/pack-release.sh`（Bash、`set -euo pipefail`）：支持 `--version`、`--output`、`--skip-tests`，执行双目标 `build`/`test`/`pack`，校验严格产出 5 核心 `.nupkg` 并输出 SHA-256 摘要
    - `scripts/verify-e2e.sh`（Bash、`set -euo pipefail`）：在临时隔离目录一键执行“5 主包打包 → `dotnet tool install Dotrack.Host` → `dotrack version` → `dotrack plugin init` → 双目标 `dotnet pack`（断言零 `NU5100`/`NU5128`）→ `source disable nuget.org` + `source add` → `plugin install` → 执行插件命令（`text` & `json`）→ 验证 `config` 敏感脱敏/`--reveal` → 验证 `completion bash` 与 `__complete` 动态补全 → `dotrack doctor --skip-network --output json`”全链路并自动清理临时目录
    - `.github/workflows/ci.yml`：`ubuntu-latest` / `windows-latest` / `macos-latest` 三端矩阵，安装 `.NET 8.0.x` + `.NET 10.0.x` SDK，执行 `build`、`test`、`pack-release.sh --skip-tests`、`verify-e2e.sh` 与 Linux `.nupkg` 制品上传
- 版本和证据：
  - 基于已验收 `T11` 工作区快照（工作区未提交，供主责审查真实 diff）
- 检查和验收：
  - `bash scripts/verify-e2e.sh`（Git Bash 实跑全新隔离环境 5 分钟闭环）：**一次通过，总耗时 30s**（安装真实 `dotrack 0.1.0` 工具、创建并双目标打包 `Acme.QuickStartPlugin`、安装运行 `quick-greet`、验证敏感配置掩码与 `--reveal`、`completion` 动态补全及 `doctor` 全绿 `"healthy": true`，临时目录已自动清理）
  - `dotnet build Dotrack.sln -c Release`：通过，**0 Warning(s) / 0 Error(s)**（全 9 项目 × `net8.0`/`net10.0`）
  - `dotnet test Dotrack.sln -c Release --no-build`：全绿 **430/430**（0 Failed / 0 Skipped）：
    - `Dotrack.Abstractions.Tests`：`net8.0` 57/57、`net10.0` 57/57
    - `Dotrack.Core.Tests`：`net8.0` 85/85、`net10.0` 85/85
    - `Dotrack.Plugins.Tests`：`net8.0` 57/57、`net10.0` 57/57
    - `Dotrack.Host.Tests`：`net8.0` 16/16、`net10.0` 16/16
  - `bash scripts/pack-release.sh --skip-tests --output <temp>`：通过（退出码 `0`，**0 Warning 且零 "missing a readme" 提示**，严格校验 5 个主包与 SHA-256，临时目录已清理）
  - 残留检查：`samples/` `bin`/`obj` = `0`，`tests/TestPlugins/` `bin`/`obj` = `0`，仓库根无 `artifacts/` 目录
- 风险与未完成项：
  - 观测到 `Dotrack.Host.Tests` 并行运行时，`SamplesWorkspaceFixture`（`dotnet pack --no-build`）与 `HostPluginPackageFixture`（重建 `Dotrack.Abstractions` 写入 `obj/`）在 Windows 上极偶尔存在文件读写竞争（`CS2012`），后续可在 `SamplesWorkspaceFixture` 复用文件锁彻底消除（本次 `tests/` 不在 `T12` 可写范围内未改动，供主责整体验收知悉）。`docs/verification/20261216-dotrack-platform.md` 按约定留待主责最终整体验收落盘。
