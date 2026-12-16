# Task / 子任务 T05：m2-manifest-and-sdk-packaging

最后修改时间: 2026-12-16 10:20:00

## Review status / 审查状态

Draft

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T05`、方案修订 `r1`
- 交付与验收：定稿并实现 `dotrack-plugin.json` Manifest Schema v1 模型与校验，实现 `DotRack.Sdk` 自动 MSBuild 打包目标与 `MetadataLoadContext` 只读静态扫描 Task，并在 `tests/TestPlugins/` 建立测试假插件（含 `Refit` 等复杂依赖）；覆盖意图验收编号 `A06`
- 工作范围与直接依赖：
  - 可写范围：`src/DotRack.Plugins/Manifest/**`、`src/DotRack.Sdk/**`、`tests/TestPlugins/**`、`tests/DotRack.Plugins.Tests/Manifest/**`
  - 直接依赖：`T04` 已审查接受且 M1 整体验收通过
- 技术方案与检查：
  1. 在 `DotRack.Plugins/Manifest/` 实现 `PluginManifest` Schema v1 序列化、路径规范校验、`hostApiVersion` 兼容判定（`0.x` 严配 `0.Minor`、`1.0+` 按 SemVer）、确定性载荷 SHA-256 计算与 TFM 选择器（`net10.0` 优先且回退 `net8.0`，`net8.0` 仅选 `net8.0`）。
  2. 实现 `DotRack.Sdk`：`build/DotRack.Sdk.props` 与 `.targets` 自动启用 `EnableDynamicLoading=true`、`CopyLocalLockFileAssemblies=true`、`IncludeBuildOutput=false`、`SuppressDependenciesWhenPacking=true`、`<PackageType>DotRackPlugin</PackageType>`，自动排除 5 个宿主共享白名单 DLL，打包所有 TFM 输出至 `dotrack/<tfm>/`（含 `.deps.json` 与 `runtimes/`）。
  3. 实现 `DotRack.Sdk` 只读静态扫描 MSBuild Task（基于 `System.Reflection.MetadataLoadContext`）：构建期不执行插件代码，自动校验存在唯一 `IDotRackPlugin`、无重名顶层命令、无误引宿主内部包，并在输出目录（供 `plugin link`）与包根自动生成 `dotrack-plugin.json`。
  4. 在 `tests/TestPlugins/` 建立测试假插件：基础插件、含 `Refit` 及独立版本第三方依赖的插件、故意损坏/API 不兼容插件（不随主包发布）。
  5. 检查入口：执行 `dotnet pack` 打包 `DotRack.Sdk` 及测试插件，校验 `.nupkg` 内部目录结构与 Manifest 完整性，确认零 `NU5100`/`NU5128` 警告，并跑通 `dotnet test DotRack.sln`。
  6. 风险：需确保 MSBuild Task 程序集在多目标构建与 MSBuild 进程缓存下不锁文件且正确解析 `MetadataLoadContext` 依赖路径。

## Handoff and reception / 交接与接收

- 分配与授权：待 M1 验收完成并获 M2 授权后登记
- 工作区、基线和前置版本：`<workspace>/dotrack`（待填 M1 交付版本）
- 回报位置与渠道：更新本节下方进度与交付记录，并在频道 `0SHW8F4Q402JV` 同步频道任务状态
- 接收记录：待分配后填写

## Progress and submission / 进展与交付

- 进展与阻塞：待启动
- 交付：待交付
- 版本和证据：待补充
- 检查和验收：待运行
- 风险与未完成项：无
