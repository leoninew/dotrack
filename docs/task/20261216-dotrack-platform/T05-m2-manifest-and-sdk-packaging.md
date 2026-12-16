# Task / 子任务 T05：m2-manifest-and-sdk-packaging

最后修改时间: 2026-12-16 11:08:00

## Review status / 审查状态

Accepted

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

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A05-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#9`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#19`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基线提交 `d73e0d5`；勿改已提交 `DotRack.Abstractions` 除非向主责说明，勿改主责既有文档，仅更新本任务文档接收与交付章节）
- 回报位置与渠道：开工前将频道任务 `#9` 置 `in_progress` 并更新本节接收记录，完成后更新下方进展/交付章节并通过 Conflua `message_publish` 回报 `@产品`
- 接收记录：2026-12-16 11:07 `开发（0SHWFCJ4W02S4）` 已接收任务 `T05`（频道 `#9`，分配编号 `A05-01`），基于 M1 落库基线 `d73e0d5` 核对 `docs/architecture.md` 第 4、5 节与 M2 打包/扫描红线，已将频道任务 `#9` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成 Manifest Schema v1 模型/校验/摘要/TFM 选择器、`DotRack.Sdk` 自动 MSBuild 打包与 `MetadataLoadContext` 只读静态扫描 Task、`tests/TestPlugins/` 6 个假插件矩阵（含真实 `Refit` + `Newtonsoft.Json`）及双目标真实 `dotnet pack` 集成验证，待主责审查 diff 后验收；无阻塞。
- 交付：
  - `Directory.Packages.props`：锁定 `Microsoft.Build.Utilities.Core` (`17.11.48`，已避开 `17.11.31` 的 `NU1903` 漏洞告警)、`System.Reflection.MetadataLoadContext` (`8.0.1`)、`Refit` (`8.0.0`)、`Newtonsoft.Json` (`13.0.3`)。
  - `src/DotRack.Plugins/Manifest/`（5 文件，继续严守零引用 `DotRack.Core`/`Host`/`Sdk`/`System.CommandLine`）：
    - `SharedContractWhitelist.cs`（显式 5 程序集白名单）
    - `PluginManifest.cs`（Schema v1 全字段 DTO 与 UTF-8 JSON 序列化器 `PluginManifestSerializer`）
    - `PayloadChecksumCalculator.cs`（单文件 SHA-256、规范正斜线路径按 `StringComparer.Ordinal` 升序排除 `dotrack-plugin.json` 的确定性 `filesHash` 与整包校验 `VerifyDirectoryIntegrity`）
    - `ManifestValidator.cs`（必填字段、正斜线相对路径防穿越、`HostApiVersion` 兼容与 `IsIncompatibleApi` 标记、顶层命令重名/别名冲突、`.nuspec` `id`/`version` 一致性核对）
    - `TargetFrameworkSelector.cs`（`net10.0` 优先且回退 `net8.0`；`net8.0` 严格只选 `net8.0` 并对 `net10.0`-only 包报明确 `.NET 10` 运行时提示）
  - `src/DotRack.Sdk/`（7 文件）：
    - `Tasks/SdkManifestModel.cs`、`Tasks/GenerateDotRackPluginManifestTask.cs`（基于 `System.Reflection.MetadataLoadContext` 只读静态扫描，零插件代码执行；阻断 `DOTRACK001` 误引宿主内部包、`DOTRACK002` 缺失入口、`DOTRACK003` 多入口、`DOTRACK004` 顶层命令冲突；读取 `[PluginMetadata]` 并输出每 TFM 本地 `dotrack-plugin.json` 供 `plugin link`）、`Tasks/AssembleDotRackPackageTask.cs`（外层打包合并全 TFM 生成包根 `dotrack-plugin.json` 及精确 `checksum.filesHash`）
    - `build/DotRack.Sdk.props`、`build/DotRack.Sdk.targets`、`build/_._`、`DotRack.Sdk.csproj`（Task 及 `System.Reflection.MetadataLoadContext.dll` 打包至 `tasks/net8.0/`；`props`/`targets` 同步打入 `build/`、`buildTransitive/`、`buildMultiTargeting/`；插件侧自动开启 `EnableDynamicLoading=true`、`CopyLocalLockFileAssemblies=true`、`IncludeBuildOutput=false`、`SuppressDependenciesWhenPacking=true`、`PackageType=DotRackPlugin`，精确剥离 5 个共享白名单 DLL，全资产打入 `dotrack/<tfm>/` 且零 `NU5100`/`NU5128`）
  - `tests/TestPlugins/`（14 文件，未加入 `DotRack.sln` 且不随主包发布）：`Directory.Build.props`、`Directory.Packages.props`、`BasicTestPlugin`（`net8.0;net10.0`）、`RefitAndConflictPlugin`（`net8.0;net10.0`，真实 `Refit` 源生成接口 + `Newtonsoft.Json`）、`Net8OnlyTestPlugin`、`Net10OnlyTestPlugin`、`IncompatibleApiPlugin`（`HostApiVersion="9.9"`）、`BrokenInitPlugin`（`Configure` 抛异常供 `T06` 复用）。
  - `tests/DotRack.Plugins.Tests/`（新增 2 文件）：
    - `Manifest/ManifestValidationAndChecksumTests.cs`
    - `Sdk/DotRackSdkPackagingTests.cs`（隔离本地 NuGet 源与独立 `globalPackagesFolder` + 跨进程打包锁，真实执行 `dotnet pack` 校验 `BasicTestPlugin`、`RefitAndConflictPlugin`、`Net8Only`/`Net10Only`/`IncompatibleApi` 的 `.nupkg`、`.nuspec`、白名单剥离、SHA-256 完整性及 4 项 `DOTRACK001`–`DOTRACK004` 负向阻断）
- 版本和证据：工作区未提交改动（基于 `d73e0d5`，未执行 `git commit`/`push`，未改动主责文档，打包临时目录已清理且 `tests/TestPlugins/` 零 `bin`/`obj` 残留）。
- 检查和验收：
  - `dotnet build DotRack.sln -c Release` → `Build succeeded. 0 Warning(s), 0 Error(s)`（9 项目 × `net8.0`/`net10.0`）
  - `dotnet test DotRack.sln -c Release --no-build` → 退出码 `0`（共 272 Passed / 0 Failed）：
    - `DotRack.Abstractions.Tests`：`net8.0` 57/57、`net10.0` 57/57
    - `DotRack.Core.Tests`：`net8.0` 60/60、`net10.0` 60/60
    - `DotRack.Host.Tests`：`net8.0` 7/7、`net10.0` 7/7
    - `DotRack.Plugins.Tests`：`net8.0` 12/12、`net10.0` 12/12（含双目标真实 `dotnet pack` 集成与负向扫描测试）
  - `dotnet pack DotRack.sln -c Release --no-build -o <temp>` → 退出码 `0`（0 Warning），仅产出 5 个主包（`Abstractions`/`Core`/`Host`/`Plugins`/`Sdk`），无假插件混入，临时目录已清理。
- 风险与未完成项：
  - NuGet Pack 对自定义目录（`tasks/net8.0/` 与 `dotrack/<tfm>/`）会触发 `NU5100`，已在 `DotRack.Sdk.csproj` 与 `DotRack.Sdk.props` 内置 `<NoWarn>$(NoWarn);NU5100</NoWarn>` 使插件项目零配置实现零警告打包。
  - `SdkLocalFeedFixture` 可在 `T06`/`T07` 中直接复用，用于向隔离 ALC 运行时与离线 `.nupkg` 安装测试提供真实打包产物。
