# Plan / 计划：dotrack-platform

最后修改时间: 2026-12-16 14:00:00

## Review status / 审查状态

Accepted

## Intent basis / 意图依据

- 总意图：[docs/intent/20261216-dotrack-platform.md](../intent/20261216-dotrack-platform.md)（状态：`Accepted`）
- 架构基线：[docs/architecture.md](../architecture.md)（已确认定稿）
- 覆盖范围与验收编号：M1（`A01`–`A05`）、M2（`A06`–`A08`）、M3（`A09`–`A11`）、M4（`A12`–`A13`）

## Technical decisions / 技术设计与决策

所有跨模块架构决策均已沉淀于 [docs/architecture.md](../architecture.md)，本计划执行以下关键边界：

1. **命令引擎与零契约泄露**：`Dotrack.Core` 内部封装 `System.CommandLine` 2.0 稳定版；`Dotrack.Abstractions` 零解析库引用；统一校正解析/校验失败退出码为 `2`、取消为 `130`、运行错误为 `1`；全局选项不占单字母短别名且允许子命令局部遮蔽 `--output`。
2. **最小共享白名单**：`PluginLoadContext` 仅共享 `Dotrack.Abstractions`、`Microsoft.Extensions.DependencyInjection.Abstractions`、`Microsoft.Extensions.Configuration.Abstractions`、`Microsoft.Extensions.Logging.Abstractions`、`Microsoft.Extensions.Primitives`（5 个程序集），契约下界锁定 `8.0.x`。
3. **插件载荷与 SDK 打包**：采用 `dotrack/<tfm>/` + `<PackageType>DotrackPlugin</PackageType>` + `dotrack-plugin.json` Schema v1，`Dotrack.Sdk` 通过 `EnableDynamicLoading=true` 与 `MetadataLoadContext` 只读静态扫描 Task 自动生成 Manifest 与打包载荷。
4. **私有源与凭据**：独立 `<ConfigDir>/sources.json` + 5 级跨平台凭据优先级（`stdin/env` > `DOTRACK_SOURCE_*` > `secretRef: env:` > DPAPI/Keyring/`0600` 回退 > 可选 `nuget.config`），覆盖 Basic/PAT/API Key/Bearer。
5. **白标宿主复用与基线修正**：可复用宿主构建器及内置命令下沉至 `Dotrack.Core` / `Dotrack.Plugins`，`Dotrack.Host` 保持极薄 `dotnet tool` 入口；`T01` 首步将 `global.json` 从无效的 `10.0.0` 修正为 `10.0.100`。
6. **恢复与回滚**：每个阶段按独立子任务分批提交与验证；M1–M4 任一子任务未过双目标门禁前不解锁下游依赖；M2/M3 插件安装与升级采用 staging 目录 + 原子替换，失败回滚不留脏状态。

## Implementation steps / 实施步骤

按 4 个里程碑（M1 → M2 → M3 → M4）顺序推进，每个里程碑收口后运行整套双目标验证：

1. **阶段 M1（`T01` → `T02` → `T03` → `T04`）**：建立双目标 5 项目与测试骨架、定稿 `Dotrack.Abstractions` 契约、实现 `Dotrack.Core` 命令引擎与多 Profile 分层配置及内置 `version`/`config` 命令、完成 `Dotrack.Host` 骨架与双目标真实子进程 E2E 验证。
2. **阶段 M2（`T05` → `T06` → `T07`）**：实现 `dotrack-plugin.json` Manifest 与 `Dotrack.Sdk` 自动打包（含 `Refit` 等测试假插件）、实现 `Dotrack.Plugins` 注册表/命令索引/ALC 隔离按需懒加载与故障降级、打通离线 `.nupkg` 与 `plugin link/unlink/list/info/enable/disable` 闭环。
3. **阶段 M3（`T08` → `T09` → `T10`）**：实现 `source` 私有源管理与跨平台凭据存储、实现基于 `NuGet.Protocol` 的原子 `plugin install/upgrade/uninstall`（本地目录源 + BaGet 私有源 E2E）、实现 `doctor` 全链路诊断。
4. **阶段 M4（`T11` → `T12`）**：实现 Shell 自动补全、插件脚手架、配置敏感项脱敏与 `samples/` 最小插件/白标宿主示例；补齐活文档、打包发布基线并完成全新环境 5 分钟闭环验证。

## Tasks and coordination / 子任务与协调

- **方案修订、权威协调根与主责**：修订 `r1`；权威协调根与代码工作区均为 `<workspace>/dotrack`（分支 `develop`，文档基线提交 `c0f28a9`）；主责为频道成员 `产品（0SHW8GKYR012H）`；动态负责人与实时执行状态同步维护于 Conflua 频道 `0SHW8F4Q402JV` 的 `Task` 列表。
- **阶段授权**：用户于 `channelId:0SHW8F4Q402JV` 消息 `#7` 采纳架构建议并授权 SpecFlow 任务拆分；消息 `#8` 正式授权由 `产品` 按 Lead 统筹验收、拉起 `agy+neon` 成员启动 M1 实现；消息 `#19` 授权分批提交 M1（已提交 `cf70d63`、`d73e0d5`）并正式授权启动 M2（`T05`–`T07`）；消息 `#28` 授权分批提交 M2（已提交 `e1408bb`、`17ff67a`）并正式授权启动 M3（`T08`–`T10`）；消息 `#37` 授权分批提交 M3（已提交 `376e347`、`4217080`）并正式授权启动收官阶段 M4（`T11`–`T12`）。

### 任务定义表（直接依赖权威来源）

频道里程碑父任务：`#1 [M1]` → `#2 [M2]` → `#4 [M3]` → `#6 [M4]`。

| ID | 阶段 | 频道任务 | 任务文档 | 直接前置任务与版本要求 | 预期交付与验收归属 |
| --- | --- | --- | --- | --- | --- |
| T01 | M1 | `#3` | `docs/task/20261216-dotrack-platform/T01-m1-solution-and-abstractions.md` | 无（基线 `docs/architecture.md`） | 修正 `global.json`，搭齐 5 核心项目 + 4 测试项目骨架，定稿 `Dotrack.Abstractions` 契约与纯度反射测试（`A01`, `A02`） |
| T02 | M1 | `#5` | `docs/task/20261216-dotrack-platform/T02-m1-command-engine.md` | `T01`（`accepted`） | `Dotrack.Core` 命令引擎、强类型绑定、校验归因、冲突检测、`System.CommandLine` 2.0 适配、流隔离与 `0/1/2/130` 退出码及对等单测（`A03`） |
| T03 | M1 | `#7` | `docs/task/20261216-dotrack-platform/T03-m1-config-and-builtin-commands.md` | `T02`（`accepted`） | `IHostPaths`、5 层多 Profile 分层配置与 `--show-source`、`DotrackHostBuilder`、内置 `version` 与 `config` 全套子命令及单测（`A04`） |
| T04 | M1 | `#8` | `docs/task/20261216-dotrack-platform/T04-m1-host-and-e2e-verification.md` | `T03`（`accepted`） | `Dotrack.Host` 极薄入口、Stage 0 早解析 `--no-plugin`、信号→`130`、`Plugins`/`Sdk` M1 扩展点占位、双目标真实子进程 E2E（`A05`） |
| T05 | M2 | `#9` | `docs/task/20261216-dotrack-platform/T05-m2-manifest-and-sdk-packaging.md` | `T04`（M1 整体验收 `accepted`） | Manifest Schema v1 模型与校验、`Dotrack.Sdk` 自动 MSBuild 打包与 `MetadataLoadContext` 静态扫描 Task、测试假插件（含 `Refit`）（`A06`） |
| T06 | M2 | `#10` | `docs/task/20261216-dotrack-platform/T06-m2-alc-runtime-and-lazy-loading.md` | `T05`（`accepted`） | `plugins.json` 注册表、版本化目录、`command-index.json` 缓存、`PluginLoadContext`（5 白名单 + `AssemblyDependencyResolver`）、按需懒加载与 `degraded` 隔离（`A07`） |
| T07 | M2 | `#11` | `docs/task/20261216-dotrack-platform/T07-m2-local-plugin-cli.md` | `T06`（`accepted`） | 离线 `.nupkg` 原子事务安装与回滚、`plugin link/unlink/list/info/enable/disable/uninstall` 及双目标不联网闭环 E2E（`A08`） |
| T08 | M3 | `#12` | `docs/task/20261216-dotrack-platform/T08-m3-sources-and-credentials.md` | `T07`（M2 整体验收 `accepted`） | `sources.json` 管理、Basic/PAT/API Key/Bearer 认证、`ICredentialStore` 跨平台凭据、`nuget.config` 兼容、`source` 命令与集成测试（`A09`） |
| T09 | M3 | `#13` | `docs/task/20261216-dotrack-platform/T09-m3-nuget-protocol-lifecycle.md` | `T08`（`accepted`） | `NuGet.Protocol` 原生查询/SemVer2 prerelease/下载/校验/原子安装升级回滚与 BaGet 本地私有源 E2E（`A10`） |
| T10 | M3 | `#14` | `docs/task/20261216-dotrack-platform/T10-m3-doctor-diagnostics.md` | `T09`（`accepted`） | `dotrack doctor` 全链路诊断（路径/配置/源连通性/插件校验和/索引一致性/降级检测）与 E2E（`A11`） |
| T11 | M4 | `#15` | `docs/task/20261216-dotrack-platform/T11-m4-dx-completion-and-masking.md` | `T10`（M3 整体验收 `accepted`） | PowerShell/Bash/Zsh 自动补全、插件脚手架、配置敏感项脱敏、`samples/MinimalPlugin` 与 `samples/WhiteLabelHost`（`A12`） |
| T12 | M4 | `#16` | `docs/task/20261216-dotrack-platform/T12-m4-docs-and-release-baseline.md` | `T11`（`accepted`） | 插件开发与运维活文档、打包发布脚本/CI 门禁与全新环境 5 分钟闭环验证（`A13`） |

### 依赖图与执行批次校验

- 校验结果：12 个任务 ID 唯一（`T01`–`T12`），所有文档路径可定位，无自依赖、无环。
- 依赖链（`A → B` 表示 B 直接依赖 A 的交付）：
  `T01 → T02 → T03 → T04（M1 验收） → T05 → T06 → T07（M2 验收） → T08 → T09 → T10（M3 验收） → T11 → T12（M4 验收）`
- 说明：由于 M1 中 `T02`/`T03` 共享 `src/Dotrack.Core`、M2 中 `T06`/`T07` 共享 `src/Dotrack.Plugins`、M3 中 `T08`/`T09`/`T10` 共享 `src/Dotrack.Plugins`，采用串行依赖隔离共享写入；未来若进入 M2/M3 时有独立测试夹具或文档并行需求，可经方案修订递增后再拆出独立只写分支。

### 执行状态说明

- 动态负责人、执行状态（`todo` / `in_progress` / `blocked` / `done` / `cancelled`）与依赖链实时维护于 Conflua 频道 `0SHW8F4Q402JV` 的频道 `Task`（4 个里程碑父任务 `#1/#2/#4/#6` + 12 个子任务 `#3/#5/#7–#16`）。
- 仓库静态交付基线、交付版本（提交哈希/diff）与审查结论在各子任务文档及对应阶段验证文档 `docs/verification/20261216-dotrack-platform.md` 中留痕。
- **集成顺序与责任**：由主责 `产品（0SHW8GKYR012H）` 按批次推进或向后续加入频道的执行者定向派发；每完成一个阶段（M1/M2/M3/M4）执行一次全仓双目标验收并更新验证记录。
- **分配历史**：
  - `2026-12-16 10:28`：`T01`（频道 `#3`），分配编号 `A01-01`，分配给 `开发（0SHWFCJ4W02S4，antigravity / gemini-4-neon / high）`，依据频道消息 `#8` 授权 → `2026-12-16 10:32` 已审查 diff 并独立双目标实测通过（`A01`/`A02` 验收通过，频道 `#3` 置 `done`）。
  - `2026-12-16 10:32`：`T02`（频道 `#5`），分配编号 `A02-01`，分配给 `开发（0SHWFCJ4W02S4）`，基于已验收 `T01` 工作区交付推进 → `2026-12-16 10:42` 已审查核心源码、主责顺手修平 2 处边界并复测全绿（`Core.Tests` 双目标 41/41，`A03` 验收通过，频道 `#5` 置 `done`）。
  - `2026-12-16 10:42`：`T03`（频道 `#7`），分配编号 `A03-01`，分配给 `开发（0SHWFCJ4W02S4）`，基于已验收 `T02` 工作区交付推进 → `2026-12-16 10:48` 已审查全部源码、确认零 `GetEntryAssembly()` 并独立复测全绿（`Core.Tests` 双目标 60/60，`A04` 验收通过，频道 `#7` 置 `done`）。
  - `2026-12-16 10:48`：`T04`（频道 `#8`），分配编号 `A04-01`，分配给 `开发（0SHWFCJ4W02S4）`，基于已验收 `T03` 工作区交付推进（M1 收官） → `2026-12-16 10:52` 已审查全部代码并完成 M1 全量独立验证（Release/Debug 双目标 254/254 全绿、5 包 `dotnet pack` 零警告、`A01`–`A05` 全部通过，验证记录见 `docs/verification/20261216-dotrack-platform.md`，频道 `#8` 与 `#1 [M1]` 置 `done`）；已于 `2026-12-16 11:06` 分批提交至本地 `develop`（`cf70d63`、`d73e0d5`）。
  - `2026-12-16 11:08`：`T05`（频道 `#9`），分配编号 `A05-01`，分配给 `开发（0SHWFCJ4W02S4）`，基于 M1 提交 `d73e0d5` 依据消息 `#19` 授权启动 M2 → `2026-12-16 11:20` 已审查全部源码、主责修平 `AssembleDotrackPackageTask` 仅算 `dotrack/**` 载荷哈希边界并复测双目标全绿（`Plugins.Tests` 12/12 × 2，`A06` 验收通过，频道 `#9` 置 `done`）。
  - `2026-12-16 11:20`：`T06`（频道 `#10`），分配编号 `A06-01`，分配给 `开发（0SHWFCJ4W02S4）`，基于已验收 `T05` 工作区交付推进 → `2026-12-16 11:30` 已审查全部源码、主责补强 `CorePluginBuilder` 暂存事务提交并双目标复测全绿（全仓 292/292，`A07` 验收通过，频道 `#10` 置 `done`）。
  - `2026-12-16 11:30`：`T07`（频道 `#11`），分配编号 `A07-01`，分配给 `开发（0SHWFCJ4W02S4）`，基于已验收 `T06` 工作区交付推进（M2 收官） → `2026-12-16 11:36` 已审查全部源码并完成 M2 全量独立验证（Release/Debug 双目标 304/304 全绿、5 主包 `dotnet pack` 零警告、`A06`–`A08` 全部通过，验证记录见 `docs/verification/20261216-dotrack-platform.md`，频道 `#11` 与 `#2 [M2]` 置 `done`）；已于 `2026-12-16 11:38` 分批提交至本地 `develop`（`e1408bb`、`17ff67a`）。
  - `2026-12-16 11:40`：`T08`（频道 `#12`），分配编号 `A08-01`，分配给 `开发（0SHWFCJ4W02S4）`，基于 M2 提交 `17ff67a` 依据消息 `#28` 授权启动 M3（私有 NuGet 源、5 级跨平台凭据体系与 `source` 命令） → `2026-12-16 11:51` 已审查全部源码、主责补强 DPAPI 解密异常归类/`DotrackApplication` 注入环境变量衔接/`source add` 相对本地路径绝对化并完成双目标独立复测（全仓 340/340 全绿，`A09` 验收通过，频道 `#12` 置 `done`）。
  - `2026-12-16 11:51`：`T09`（频道 `#13`），分配编号 `A09-01`，分配给 `开发（0SHWFCJ4W02S4）`，基于已验收 `T08` 工作区交付推进（原生 `NuGet.Protocol` 远程/本地目录源插件安装/升级/回滚与私有源 HTTP 集成测试） → `2026-12-16 12:10` 已审查全部源码、主责补强 `DownloadPackageAsync` 包 ID/版本路径段校验并完成双目标独立复测（全仓 356/356 全绿，`tests/TestPlugins/` 零残留，`A10` 验收通过，频道 `#13` 置 `done`）。
  - `2026-12-16 12:10`：`T10`（频道 `#14`），分配编号 `A10-01`，分配给 `开发（0SHWFCJ4W02S4）`，基于已验收 `T09` 工作区交付推进（M3 收官：`dotrack doctor` 全链路诊断与双目标 E2E） → `2026-12-16 12:24` 已审查全部源码、主责补强 `config.json` 合法指定非默认 `activeProfile` 但对应 Profile 文件损坏时的回退检出与回归用例，并完成 M3 全量独立验证（Release/Debug 双目标 372/372 全绿、5 主包 `dotnet pack` 零警告、`A09`–`A11` 全部通过，验证记录见 `docs/verification/20261216-dotrack-platform.md`，频道 `#14` 与 `#4 [M3]` 置 `done`）；已于 `2026-12-16 13:13` 分批提交至本地 `develop`（`376e347`、`4217080`）。
  - `2026-12-16 13:15`：`T11`（频道 `#15`），分配编号 `A11-01`，分配给 `开发（0SHWFCJ4W02S4）`，基于 M3 提交 `4217080` 依据消息 `#37` 授权启动 M4（Shell 自动补全、插件脚手架 `plugin init`、配置敏感项脱敏与 `samples/` 最小插件及白标宿主示例） → `2026-12-16 13:34` 已审查全部源码并独立双目标复测通过（Release 双目标 430/430 全绿、5 主包 0 Warning 打包、`samples/` 与 `tests/TestPlugins/` 零残留，`A12` 验收通过，频道 `#15` 置 `done`）。
  - `2026-12-16 13:34`：`T12`（频道 `#16`），分配编号 `A12-01`，分配给 `开发（0SHWFCJ4W02S4）`，基于已验收 `T11` 工作区交付推进（M4 项目收官：活文档、包级 README、打包/验证 Bash 脚本、跨 OS CI 流水线与全新隔离环境 `dotnet tool` 5 分钟闭环实测） → `2026-12-16 14:00` 已审查全部改动、修正 3 处文档细节并根治多夹具跨进程并发打包竞争，独立完成 Release/Debug 双目标 430/430 全绿、`pack-release.sh` 零 Warning / 零 README 提示及 `verify-e2e.sh` 16s 闭环验收（`A13` 验收通过，最终验证报告落盘 `docs/verification/20261216-dotrack-platform.md`，频道 `#16` 与 `#6 [M4]` 置 `done`）。

## Checks and review / 检查与审查记录

- **统一检查入口**：

```bash
dotnet build Dotrack.sln -c Release
dotnet test Dotrack.sln -c Release
```

- **当前偏差与风险**：
  - 当前仓库 `global.json` 版本 `10.0.0` 无效，必须在 `T01` 首步修正为 `10.0.100`，否则一切 `dotnet` 命令无法解析 SDK。
  - M2–M4 子任务细节设计将在对应前置里程碑收口时根据实际接口形态按需微调并递增方案修订。
- **用户审查结论**：用户于消息 `#7`、`#8` 采纳架构方案并授权拉起 `agy+neon` 成员启动实施，总计划置为 `Accepted`，进入 M1 实施阶段。
