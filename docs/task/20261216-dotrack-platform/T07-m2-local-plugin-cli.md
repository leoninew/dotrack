# Task / 子任务 T07：m2-local-plugin-cli

最后修改时间: 2026-12-16 11:30:00

## Review status / 审查状态

Accepted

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

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A07-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#11`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#19`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基于已验收 `T06` 工作区快照，含主责对 `CorePluginBuilder` 暂存事务提交加固；勿执行 `git commit`/`push`，勿改主责既有文档，仅更新本任务文档接收与交付章节）
- 回报位置与渠道：开工前将频道任务 `#11` 置 `in_progress` 并更新本节接收记录，完成后更新下方进展/交付章节并通过 Conflua `message_publish` 回报 `@产品`
- 接收记录：2026-12-16 11:28 `开发（0SHWFCJ4W02S4）` 已接收任务 `T07`（频道 `#11`，分配编号 `A07-01`），基于已验收 `T06` 快照核对离线 `.nupkg` 原子安装回滚、`--no-plugin` 下内置 `plugin` 管理命令始终可用与双目标真实子进程 E2E 闭环红线，已将频道任务 `#11` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成离线 `.nupkg` 原子事务安装/回滚、内置 `plugin` 全套 8 个子命令（在 `--no-plugin` 下始终可用）以及双目标不联网真实子进程 E2E 闭环验证，待主责审查 diff 并进行 M2 整体验收；无阻塞。
- 交付：
  - `Directory.Packages.props` & `src/DotRack.Plugins/DotRack.Plugins.csproj`：锁定并引入 `NuGet.Packaging` (`7.9.1`，支持 `net8.0` 与 `net10.0` 且零 `NU1903` 漏洞告警；继续保持 `DotRack.Plugins` 零引用 `DotRack.Core`/`Host`/`Sdk`/`System.CommandLine`)。
  - `src/DotRack.Plugins/Installation/`（2 文件）：
    - `PluginOperationModels.cs`（`PluginOperationException`、`PluginInstallResult`、`PluginInfoResult`、`PluginUninstallResult`）
    - `LocalPluginManager.cs`：
      - `InstallFromPackage`：基于 `NuGet.Packaging.PackageArchiveReader` 校验 `PackageType=DotRackPlugin`、Zip Slip 路径穿越防御、解压至 `<CacheDir>/staging/<id>-<guid>/`、安装前全量预检（Manifest Schema v1 + `.nuspec` id/version 一致性 + `HostApiVersion` 兼容/`--force` 警告 + `dotrack/**` SHA-256 完整性 + `TargetFrameworkSelector` + 顶层命令冲突）、跨卷安全原子切换目录 + 失败回滚与备份恢复 + `finally` 清理 staging；
      - `LinkDirectory` / `Unlink`（校验本地目录 Manifest 与排除 5 白名单 DLL 的 SHA-256，`unlink` 仅解绑绝不删开发者目录）；
      - `List` / `GetInfo` / `Enable` / `Disable` / `Uninstall`（损坏或已删目录的 `degraded` 插件仍可安全清理注册表与索引，并对 Windows 文件锁做短重试）。
  - `src/DotRack.Plugins/Commands/`（9 文件，全部支持 `--output text|json`）：`PluginCommand.cs`、`PluginInstallCommand.cs`、`PluginLinkCommand.cs`、`PluginUnlinkCommand.cs`、`PluginListCommand.cs`、`PluginInfoCommand.cs`、`PluginEnableCommand.cs`、`PluginDisableCommand.cs`、`PluginUninstallCommand.cs`。
  - `src/DotRack.Host/DotRackApplication.cs`：在 `ConfigureServices` + `ConfigureCommands` 中无条件注册 `PluginRegistryStore`、`LocalPluginManager` 与全部内置 `plugin` 命令，确保 `--no-plugin` / `DOTRACK_NO_PLUGIN=1` 下 `plugin list`/`uninstall` 等恢复排障命令始终可用。
  - 测试套件（新增 2 文件）：
    - `tests/DotRack.Plugins.Tests/Installation/LocalPluginManagerTests.cs`（覆盖离线安装/重装无 staging 残留、`IncompatibleApi` 拒绝与 `--force` 警告、篡改 `.nupkg` SHA-256 拒绝并回滚保持原版本、`Net10Only` 拦截、`link`/`unlink` 保目录及 `degraded` 卸载）
    - `tests/DotRack.Host.Tests/Plugins/PluginLifecycleE2ETests.cs`（双目标 `net8.0` & `net10.0` 真实 `dotnet DotRack.Host.dll` 子进程不联网闭环 E2E：`Basic` + `Refit` 离线安装与执行、`list`/`info`/`disable`/`enable`、`--no-plugin`/`DOTRACK_NO_PLUGIN=1` 下 `plugin list`/`uninstall`、`link`/`unlink`、`IncompatibleApi` 拒绝、`BrokenInit` 降级与恢复卸载、以及 `Net8Only`/`Net10Only` 跨 TFM 实测）
- 版本和证据：工作区未提交改动（基于已验收 `T06` 快照，未执行 `git commit`/`push`，未改动 `DotRack.Abstractions` 及主责文档，打包临时目录已清理）。
- 检查和验收：
  - `dotnet build DotRack.sln -c Release` → `Build succeeded. 0 Warning(s), 0 Error(s)`（9 项目 × `net8.0`/`net10.0`）
  - `dotnet test DotRack.sln -c Release --no-build` → 退出码 `0`（全仓 304 Passed / 0 Failed）：
    - `DotRack.Abstractions.Tests`：`net8.0` 57/57、`net10.0` 57/57
    - `DotRack.Core.Tests`：`net8.0` 60/60、`net10.0` 60/60
    - `DotRack.Plugins.Tests`：`net8.0` 25/25、`net10.0` 25/25
    - `DotRack.Host.Tests`：`net8.0` 10/10、`net10.0` 10/10
  - `dotnet pack DotRack.sln -c Release --no-build -o <temp>` → 退出码 `0`（0 Warning），仅产出 5 个主包（`Abstractions`/`Core`/`Host`/`Plugins`/`Sdk`），临时目录已清理。
- 风险与未完成项：
  - M2 阶段验证文档更新（`docs/verification/20261216-dotrack-platform.md`）按分工留待主责 M2 整体验收阶段生成。
  - M3（`T08`–`T10`）将基于 `LocalPluginManager` 复用其 `.nupkg` 原子安装与回滚管线，无缝扩展远程 NuGet 源查询/下载、私有源认证与 `doctor` 诊断。
