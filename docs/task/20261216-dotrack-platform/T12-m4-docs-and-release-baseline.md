# Task / 子任务 T12：m4-docs-and-release-baseline

最后修改时间: 2026-12-16 10:22:00

## Review status / 审查状态

Draft

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T12`、方案修订 `r1`
- 交付与验收：补齐插件开发手册、私有源与运维指南、打包发布脚本/CI 流水线基线，并完成全新环境 5 分钟端到端闭环验收，收口 M4；覆盖意图验收编号 `A13`
- 工作范围与直接依赖：
  - 可写范围：`README.md`、`docs/**`、`scripts/**`、`.github/workflows/**`（如适用）
  - 直接依赖：`T11` 已审查接受（依赖全部 M1–M4 能力与 `samples/` 示例就绪）
- 技术方案与检查：
  1. 编写并核对活文档（均以实际代码与 `--help` 实测输出为准）：
     - `README.md` 快速开始与完整特性边界更新；
     - `docs/plugin-development.md`（插件开发、调试 `plugin link`、`DotRack.Sdk` 自动打包与发布指南）；
     - `docs/private-sources-and-ops.md`（私有 NuGet 源配置、凭据策略、CI 集成与 `doctor` 排障指南）；
     - 同步复核 `docs/architecture.md` 与 `docs/roadmap.md`，确保“已实现”与“计划中”状态完全与代码一致。
  2. 提供统一打包与校验脚本（Bash 语法，产出 `DotRack.Abstractions`、`DotRack.Core`、`DotRack.Plugins`、`DotRack.Sdk`、`DotRack.Host` 全部 `.nupkg`）及 CI 质量门禁配置（覆盖 `net8.0;net10.0`）。
  3. 执行全新隔离环境 5 分钟验收演练：安装打包出的 `dotrack` 全局/本地工具 → 通过脚手架创建并打包插件 → 推送至本地目录源/私有源 → `dotrack source add` + `dotrack plugin install` → 执行插件命令与 `dotrack doctor`。
  4. 检查入口：全量 `dotnet build DotRack.sln -c Release`、`dotnet test DotRack.sln -c Release`、`dotnet pack DotRack.sln -c Release` 及全新环境闭环实测，完善 `docs/verification/20261216-dotrack-platform.md` 最终整体验证报告。
  5. 风险：文档命令示例必须在真实环境逐条复跑核对，避免参数名与帮助文案漂移。

## Handoff and reception / 交接与接收

- 分配与授权：待 M4 授权且 `T11` 验收后登记
- 工作区、基线和前置版本：`<workspace>/dotrack`（待填 `T11` 交付版本）
- 回报位置与渠道：更新本节下方进度与交付记录，并在频道 `0SHW8F4Q402JV` 同步频道任务状态与项目最终验收交付汇报
- 接收记录：待分配后填写

## Progress and submission / 进展与交付

- 进展与阻塞：待启动
- 交付：待交付
- 版本和证据：待补充
- 检查和验收：待运行
- 风险与未完成项：无
