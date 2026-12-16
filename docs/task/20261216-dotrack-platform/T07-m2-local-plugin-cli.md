# Task / 子任务 T07：m2-local-plugin-cli

最后修改时间: 2026-12-16 10:20:00

## Review status / 审查状态

Draft

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T07`、方案修订 `r1`
- 交付与验收：实现本地 `.nupkg` 离线原子安装与 `plugin link/unlink/list/info/enable/disable/uninstall` 命令，挂载至 `DotRack.Host` 并完成双目标不联网端到端闭环验证，收口 M2；覆盖意图验收编号 `A08`
- 工作范围与直接依赖：
  - 可写范围：`src/DotRack.Plugins/Commands/**`、`src/DotRack.Plugins/Installation/**`、`src/DotRack.Host/**`、`tests/DotRack.Host.Tests/Plugins/**`
  - 直接依赖：`T06` 已审查接受（依赖注册表、命令索引与 ALC 懒加载运行时）
- 技术方案与检查：
  1. 实现基于 `NuGet.Packaging.PackageArchiveReader` 的离线 `.nupkg` 安装管线：staging 临时目录解压 → 校验 `.nuspec` 与 Manifest 一致性/`hostApiVersion`/SHA-256/顶层命令冲突 → 原子激活并更新 `plugins.json` 与 `command-index.json`，失败自动回滚不留残留。
  2. 实现内置 `plugin` 子命令（全部支持 `--output text|json`）：`install <path.nupkg>`（离线文件安装）、`link <dir>`（本地开发目录直连调试）、`unlink <id>`、`list`（展示状态 `enabled`/`disabled`/`degraded`/`linked`）、`info <id>`、`enable <id>`、`disable <id>`、`uninstall <id>`（确保损坏/降级插件仍可安全卸载）。
  3. 编写双目标（`net8.0` & `net10.0`）端到端测试：离线打包假插件 → 本地安装或 `link` → 验证 `--help`/`version`/`config` 零加载 → 懒加载执行普通及 `Refit` 插件命令 → 验证损坏与 API 不兼容插件降级及可卸载。
  4. 检查入口：`dotnet build DotRack.sln -c Release` 与 `dotnet test DotRack.sln -c Release`（双目标全绿），并更新 `docs/verification/20261216-dotrack-platform.md` 的 M2 验证记录。
  5. 风险：Windows 文件句柄锁定下卸载/回滚临时目录需注意释放已关闭流并处理重试。

## Handoff and reception / 交接与接收

- 分配与授权：待 M2 授权且 `T06` 验收后登记
- 工作区、基线和前置版本：`<workspace>/dotrack`（待填 `T06` 交付版本）
- 回报位置与渠道：更新本节下方进度与交付记录，并在频道 `0SHW8F4Q402JV` 同步频道任务状态与 M2 整体验收汇报
- 接收记录：待分配后填写

## Progress and submission / 进展与交付

- 进展与阻塞：待启动
- 交付：待交付
- 版本和证据：待补充
- 检查和验收：待运行
- 风险与未完成项：无
