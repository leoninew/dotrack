# Task / 子任务 T06：m2-alc-runtime-and-lazy-loading

最后修改时间: 2026-12-16 10:20:00

## Review status / 审查状态

Draft

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T06`、方案修订 `r1`
- 交付与验收：实现 `DotRack.Plugins` 插件注册表（`plugins.json`）、版本化隔离目录、命令索引缓存（`command-index.json`）、基于 5 程序集白名单与 `AssemblyDependencyResolver` 的 `PluginLoadContext` 按需懒加载与单插件故障降级隔离（`degraded`）；覆盖意图验收编号 `A07`
- 工作范围与直接依赖：
  - 可写范围：`src/DotRack.Plugins/Registry/**`、`src/DotRack.Plugins/Loading/**`、`tests/DotRack.Plugins.Tests/Registry/**`、`tests/DotRack.Plugins.Tests/Loading/**`
  - 直接依赖：`T05` 已审查接受（依赖 Manifest Schema v1 与测试假插件产物）
- 技术方案与检查：
  1. 实现 `<DataDir>/plugins.json` 与 `<DataDir>/command-index.json` 原子持久化、版本化目录管理（`<DataDir>/plugins/<id>/<version>/`）以及顶层命令冲突检测（禁止覆盖宿主内置命令或已有启用插件命令）。
  2. 实现 `PluginLoadContext`：严格执行 5 程序集显式共享白名单（`DotRack.Abstractions`、`Microsoft.Extensions.{DependencyInjection,Configuration,Logging}.Abstractions`、`Microsoft.Extensions.Primitives`）→ `AssemblyDependencyResolver`（解析 `.deps.json` 与 `runtimes/<rid>/native/`）→ BCL 回退三步顺序。
  3. 接入三阶段懒加载路由：Stage 1 仅凭 `command-index.json` 注册轻量顶层占位节点（`--help`/`version`/`config`/`source`/`plugin`/`doctor` 零 ALC 创建）；Stage 2 仅激活命中的单个插件并执行 `IDotRackPlugin.Configure(IPluginBuilder)`，严禁提前 `BuildServiceProvider()`。
  4. 实现单插件异常降级隔离：文件缺失、Manifest 损坏、校验和失败、API 不兼容、加载或配置抛异常均捕获并标为 `degraded` 且记录可操作诊断信息，不影响宿主与其他健康插件。
  5. 检查入口：`dotnet test tests/DotRack.Plugins.Tests/DotRack.Plugins.Tests.csproj`（双目标覆盖：含 `Refit` 及独立版本依赖隔离、零加载验证、`degraded` 隔离、跨 `net8.0`/`net10.0` TFM 匹配）。
  6. 风险：需确保不同插件自带不同版本第三方依赖时在同一测试宿主内互不污染类型身份。

## Handoff and reception / 交接与接收

- 分配与授权：待 M2 授权且 `T05` 验收后登记
- 工作区、基线和前置版本：`<workspace>/dotrack`（待填 `T05` 交付版本）
- 回报位置与渠道：更新本节下方进度与交付记录，并在频道 `0SHW8F4Q402JV` 同步频道任务状态
- 接收记录：待分配后填写

## Progress and submission / 进展与交付

- 进展与阻塞：待启动
- 交付：待交付
- 版本和证据：待补充
- 检查和验收：待运行
- 风险与未完成项：无
