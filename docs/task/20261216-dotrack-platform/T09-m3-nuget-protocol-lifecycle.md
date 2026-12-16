# Task / 子任务 T09：m3-nuget-protocol-lifecycle

最后修改时间: 2026-12-16 10:22:00

## Review status / 审查状态

Draft

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T09`、方案修订 `r1`
- 交付与验收：基于 `NuGet.Protocol` 原生实现远程与本地目录源插件搜索、SemVer2（含 prerelease）解析、下载、校验和核对及原子化 `plugin install/upgrade/uninstall` 与失败回滚，并通过本地目录源与 BaGet 本地私有源 E2E 集成测试；覆盖意图验收编号 `A10`
- 工作范围与直接依赖：
  - 可写范围：`src/DotRack.Plugins/NuGet/**`、`src/DotRack.Plugins/Installation/**`、`src/DotRack.Plugins/Commands/Plugin*`、`tests/DotRack.Plugins.Tests/NuGet/**`
  - 直接依赖：`T08` 已审查接受（依赖源管理与跨平台凭据解析）
- 技术方案与检查：
  1. 封装 `NuGet.Protocol` 客户端（`FindPackageByIdResource` / `PackageMetadataResource` / `SourceCacheContext`）：支持按指定源或全部启用源解析、完整 `NuGetVersion` SemVer2 比较、`--version` 精确版本与 `--prerelease` 开关、缓存控制（`--no-cache` 防 `NU1102` 陈旧缓存干扰）。
  2. 扩展 `plugin install <id>` 与 `plugin upgrade <id>|--all` 复用 `T07` 原子安装事务：下载至 `<CacheDirectory>` → 解压 staging → 校验 Manifest / `hostApiVersion` / SHA-256 / 顶层命令冲突 → 原子切换激活版本并更新 `plugins.json` 与 `command-index.json`；任何中断或校验失败自动回滚并保留旧版本可用。
  3. 完善 `plugin uninstall` 清理旧版本目录与孤儿缓存。
  4. 编写自动化集成测试：覆盖本地目录源及本地私有 NuGet 服务（如 BaGet 容器或内存/轻量 HTTP NuGet V3 模拟服务与 BaGet 端到端用例），验证认证失败明确报错、prerelease 安装、版本升级与中断/篡改回滚。
  5. 检查入口：`dotnet test DotRack.sln`（双目标全绿，含私有源集成测试）。
  6. 风险：需确保认证 401/403 报错清晰可诊断，且绝不在错误日志与异常堆栈中泄露明文凭据。

## Handoff and reception / 交接与接收

- 分配与授权：待 M3 授权且 `T08` 验收后登记
- 工作区、基线和前置版本：`<workspace>/dotrack`（待填 `T08` 交付版本）
- 回报位置与渠道：更新本节下方进度与交付记录，并在频道 `0SHW8F4Q402JV` 同步频道任务状态
- 接收记录：待分配后填写

## Progress and submission / 进展与交付

- 进展与阻塞：待启动
- 交付：待交付
- 版本和证据：待补充
- 检查和验收：待运行
- 风险与未完成项：无
