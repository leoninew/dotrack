# Verification / 验证：dotrack-platform

最后修改时间: 2026-12-16 16:04:00

## Review status / 审查状态

Accepted（M1–M4 全量验收及三端实机 CI 验证全部通过）

## Scope and integration / 范围与集成

- **当前验证阶段**：**里程碑 M1–M4 全量整体验收 + 三端（Linux/macOS/Windows）实机 GitHub Actions CI 验证**（完整覆盖意图 `docs/intent/20261216-dotrack-platform.md` 全部验收编号 `A01`–`A13` 与全部 12 项子任务 `T01`–`T12`）。
- **基线与变更范围**：代码工作区 `<workspace>/dotrack`（仓库 `https://github.com/leoninew/dotrack`；M1 已提交至 `cf70d63`、`d73e0d5`，M2 已提交至 `e1408bb`、`17ff67a`，M3 已提交至 `376e347`、`4217080`，M4 已提交至 `b996b1a`、`3231d13`；跨 OS 实机 CI 验证与脚本/测试夹具加固提交于 `ci/cross-os-verify`：`d5fd87e`、`b1d746a`、`d15364a`）。
- **子任务交付与集成核对（M1）**：
  - `T01`（频道 `#3`，分配 `A01-01`，执行者 `开发`）：修正 `global.json`（`10.0.0` → `10.0.100`），建立双目标 5 核心项目 + 4 测试项目骨架并纳入 `Dotrack.sln`，完成 `Dotrack.Abstractions` 18 份纯契约与 57 项双目标契约纯度测试 → **已审查 diff 并独立复测接受（`done`）**。
  - `T02`（频道 `#5`，分配 `A02-01`，执行者 `开发`）：完成 `Dotrack.Core` 命令引擎与 `System.CommandLine` `2.0.16` 内部封装；主责审查后顺手修平 2 处边界（`Stage0ArgumentParser` 缺值不吞后续已知宿主开关 `--no-plugin`/`--help`、`--version --help` 优先帮助并补回归用例） → **已审查 diff 并独立复测接受（`done`）**。
  - `T03`（频道 `#7`，分配 `A03-01`，执行者 `开发`）：完成 `IHostPaths`（Windows/macOS/Linux XDG + `DOTRACK_HOME`）、5 层多 Profile 分层配置与原子文件存储、可复用白标 `DotrackHostBuilder`、`StderrLoggerProvider` 日志隔离与内置 `version` / `config`（6 子命令） → **已审查 diff 并独立复测接受（`done`）**。
  - `T04`（频道 `#8`，分配 `A04-01`，执行者 `开发`）：完成 `Dotrack.Plugins` M1 扩展点接口/空实现（保持零反向依赖 `Dotrack.Core`）、`Dotrack.Sdk` M1 打包骨架（含 `build/_._` 消 `NU5128`）、`Dotrack.Host` 极薄入口与 `SignalCancellationBridge`、双目标真实子进程 E2E 测试 → **已审查 diff 并独立复测接受（`done`）**。
- **子任务交付与集成核对（M2）**：
  - `T05`（频道 `#9`，分配 `A05-01`，执行者 `开发`）：实现 `dotrack-plugin.json` Schema v1 模型/SHA-256 校验与 TFM 选择、`Dotrack.Sdk` 自动 MSBuild 打包与 `MetadataLoadContext` 只读静态扫描 Task、6 个测试假插件（含 `Refit` + `Newtonsoft.Json`，隔离于 `tests/TestPlugins/` 不进 `Dotrack.sln`）；主责审查后将 `AssembleDotrackPackageTask` 校验和计算边界收敛为严格限定 `dotrack/**` 载荷文件 → **已审查 diff 并独立复测接受（`done`）**。
  - `T06`（频道 `#10`，分配 `A06-01`，执行者 `开发`）：实现 `plugins.json` 注册表、版本化安装目录、`command-index.json` 索引缓存、`PluginLoadContext`（5 共享白名单 + `AssemblyDependencyResolver`）、`IsolatedPluginRuntime` 按需懒加载与 `degraded` 故障隔离，并修平可执行父命令带子命令解析边界（`ExecutableCommandMarkerAction`）；主责审查后为 `CorePluginBuilder` 补强暂存提交事务语义（`deferCommit` + `Commit()`），确保插件 `Configure` 途中抛错不留半成品注册 → **已审查 diff 并独立复测接受（`done`）**。
  - `T07`（频道 `#11`，分配 `A07-01`，执行者 `开发`）：引入 `NuGet.Packaging` `7.9.1`（零 `NU1903`），实现 `LocalPluginManager` 离线 `.nupkg` 原子安装（Zip Slip 防御、staging 预检、跨卷安全切换与失败回滚）、9 个内置 `plugin` 命令（在 `--no-plugin` 下始终可用）及双目标不联网真实子进程 E2E → **已审查 diff 并独立复测接受（`done`）**。
- **子任务交付与集成核对（M3）**：
  - `T08`（频道 `#12`，分配 `A08-01`，执行者 `开发`）：锁定 `NuGet.Configuration`/`NuGet.Protocol` `7.9.1` 与 `System.Security.Cryptography.ProtectedData` `8.0.0`，实现 `<ConfigDir>/sources.json`（自动初始化 `nuget.org`、零明文持久化）、5 级跨平台凭据解析链（`--password-stdin`/`--password-env` > `<PREFIX>SOURCE_*`/NuGet env > `secretRef: env:` > `ICredentialStore` DPAPI/Keyring/`0600` 告警 > opt-in `nuget.config` `%ENV%` 展开）、Basic/PAT/API Key/Bearer 认证工厂与无条件挂接的 `source` 6 命令；主责审查补强 DPAPI 解密异常归类、`DotrackApplication` 注入环境变量透传与 `source add` 相对本地路径绝对化 → **已审查 diff 并独立复测接受（`done`）**。
  - `T09`（频道 `#13`，分配 `A09-01`，执行者 `开发`）：基于 `NuGet.Protocol` 实现 `NuGetPluginClient` 与 `RemotePluginManager`（支持 `--source` / 全部启用源 / opt-in `--nuget-config`、SemVer2 稳定与 `--prerelease` / `--version` / `--no-cache`、`401`/`403` 零密钥泄露诊断）、统一 `plugin install`、新增 `plugin upgrade [<id>] [--all]`、增强 `plugin uninstall` 清理历史版本目录与孤儿下载缓存，以及本地目录源与零外网依赖的真实 loopback HTTP NuGet V3 私有源集成测试；主责审查补强 `DownloadPackageAsync` 包 ID/版本路径段安全校验 → **已审查 diff 并独立复测接受（`done`）**。
  - `T10`（频道 `#14`，分配 `A10-01`，执行者 `开发`）：实现 `DotrackHostBuilder` 对 `doctor` 的坏配置降级放行与零插件 Hook 跳过、5 类零业务插件 ALC 诊断检查器（环境与 `0600` 权限、配置与 Profile JSON、源连通性与 `401`/超时/零密钥泄露、插件 Manifest/TFM/SHA-256/`degraded` 汇总、命令索引一致性与冲突）、内置 `doctor` 命令（`--skip-network`/`--strict`/`--timeout`/`--nuget-config`/`--output text|json`，退出码 `0`/`1`/`2`/`130`）及双目标真实子进程 E2E；主责审查补强 `config.json` 合法指定非默认 `activeProfile` 但对应 Profile 文件损坏时的回退读取与回归测试 → **已审查 diff 并独立复测接受（`done`）**。
- **子任务交付与集成核对（M4）**：
  - `T11`（频道 `#15`，分配 `A11-01`，执行者 `开发`）：实现 PowerShell/Bash/Zsh 自动补全（`CompletionEngine` 内封 `System.CommandLine` 2.0 `GetCompletions()` 且零 API 泄露、复用 Stage 1 占位命令零 ALC 加载）、`dotrack plugin init` 双目标插件脚手架、配置敏感项固定掩码 `********` 与 `--reveal` 明文查看（防误伤 `path`/`compat`/`pattern`/`patch`），以及不入主包的 `samples/MinimalPlugin` 与 `samples/WhiteLabelHost` 可运行双目标示例 → **已审查 diff 并独立复测接受（`done`）**。
  - `T12`（频道 `#16`，分配 `A12-01`，执行者 `开发`）：在 `Directory.Build.props` 为 5 个核心包配置 `<PackageReadmeFile>README.md</PackageReadmeFile>` 彻底消除打包 `"missing a readme"` 提示，补齐 `README.md`、`docs/plugin-development.md`、`docs/private-sources-and-ops.md` 并同步刷新 `docs/architecture.md` 与 `docs/roadmap.md`，交付 `scripts/pack-release.sh`、`scripts/verify-e2e.sh` 与三端 `.github/workflows/ci.yml`；主责审查修正 3 处文档细节（`DOTRACK001`–`DOTRACK004` 错误码精确对齐 `GenerateDotrackPluginManifestTask`、`../samples/` 相对链接与 `dotnet pack -p:RestoreAdditionalProjectSources`），并根治跨进程并行测试中 `ForbiddenRefPlugin` 与多夹具共享 `src/*/obj/` 的 `NETSDK1005`/`CS2012` 竞争（改用 `net8.0` `HintPath` 引用、`--no-restore` 与统一 `dotrack-sdk-pack-fixture.lock` 文件锁） → **已审查 diff 并完成 Release/Debug/Pack/5 分钟实跑全量验收（`done`）**。

## Acceptance results / 验收结果

| 验收 ID | 阶段 | 结果 | 证据或未满足原因 |
| --- | --- | --- | --- |
| A01 | M1 | **通过** | `global.json` 修正为 `10.0.100`；9 项目 × `net8.0`/`net10.0` 在 `Release` 与 `Debug` 均 0 Warning / 0 Error；5 非测试包 `dotnet pack` 零警告产出。 |
| A02 | M1 | **通过** | `Dotrack.Abstractions.Tests`（`net8.0` 57/57、`net10.0` 57/57）反射断言 `Dotrack.Abstractions` 零引用 `System.CommandLine`/`NuGet.*`/宿主内部程序集，非 BCL 引用严格限于 `8.0.x` 共享抽象下界。 |
| A03 | M1 | **通过** | `Dotrack.Core.Tests`（`net8.0` 60/60、`net10.0` 60/60）覆盖强类型绑定、显式 `Order`、重名与大小写选项冲突、`-pv`/`-fv`/`-sv` + `-rq`、`-O`/`-o`、`-H` 防吞尾参、`--output` 局部遮蔽、`DataAnnotations`+`IValidatableObject`、父命令默认帮助、`0/1/2/130` 退出码及 `Dotrack.Core` 公开 API 零泄露 `System.CommandLine`。 |
| A04 | M1 | **通过** | `Dotrack.Core.Tests` 覆盖 `IHostPaths` 跨 OS 模拟与 `DOTRACK_HOME` 覆写、5 层配置合并与 `--show-source` 溯源、原子 JSON 写入与坏 JSON 报错、单次 `BuildServiceProvider()`、`StderrLoggerProvider` 隔离及内置 `version` / `config` 全套 6 子命令；全仓 `src/` 静态审计零 `Assembly.GetEntryAssembly()` 调用。 |
| A05 | M1 | **通过** | `Dotrack.Plugins.Tests`（3/3 × 2）与 `Dotrack.Host.Tests`（7/7 × 2）覆盖双目标真实 `dotnet Dotrack.Host.dll` 子进程退出码 `0`/`1`/`2`、`--output json --verbose` 管道纯净度、`--no-plugin`/`DOTRACK_NO_PLUGIN=1|true` 探针零调用，以及 `SignalCancellationBridge` 与取消中断退出码 `130`。 |
| A06 | M2 | **通过** | `Dotrack.Plugins.Tests`（`Manifest`/`Sdk`）真实 `dotnet pack` 打包 `Basic`/`RefitAndConflict`/`Net8Only`/`Net10Only`/`IncompatibleApi` 假插件，断言 `PackageType=DotrackPlugin`、零 `NU5100`/`NU5128`、零 5 白名单 DLL、`.deps.json` 与 `Refit.dll` 完整打入 `dotrack/<tfm>/`、SHA-256 完整一致及 `DOTRACK001`–`DOTRACK004` 负向编译期拦截。 |
| A07 | M2 | **通过** | `Dotrack.Plugins.Tests`（`Registry`/`Loading`）验证 `--help`/`version`/`config` 零加载、单插件按需激活、`Refit` + `Newtonsoft.Json` 隔离于 `PluginLoadContext` 而 `Dotrack.Abstractions` 与宿主严格共享同实例、`net10.0` 回退 `net8.0` 与 `net8.0` 拦截 `Net10Only` 提示 `.NET 10`、`IncompatibleApi`/`BrokenInit`/篡改/损坏 Manifest 4 类故障降级隔离且 `CorePluginBuilder` 事务回滚不残留半成品注册；`PluginRuntimeBoundaryTests` 持续锁定 `Dotrack.Plugins` 零反向引用 `Core`/`Host`/`Sdk`/`System.CommandLine`。 |
| A08 | M2 | **通过** | `LocalPluginManagerTests` 与 `Dotrack.Host.Tests`（10/10 × 2）双目标真实 `dotnet Dotrack.Host.dll` 子进程不联网 E2E 覆盖离线 `.nupkg` 原子安装/重装无 staging 残留、篡改回滚不损已装版本、`link`/`unlink` 保留本地目录、`list`/`info`/`disable`/`enable`、`--no-plugin`/`DOTRACK_NO_PLUGIN=1` 下 `plugin list`/`uninstall` 排障、`IncompatibleApi` 拒绝与 `--force`、`BrokenInit` 降级与安全卸载，以及 `Net8Only`/`Net10Only` 跨 TFM 行为。 |
| A09 | M3 | **通过** | `Dotrack.Plugins.Tests`（`Sources` 18×2）覆盖 `sources.json` 自动初始化 `nuget.org` 与零明文拒绝、5 级跨平台凭据优先级、Windows DPAPI 往返、Mock Keyring 无头指引、POSIX `0600` 过宽 `stderr` 告警、`nuget.config` 默认关闭与 `%ENV%` 展开、Basic/PAT/API Key/Bearer HTTP 认证头与默认非交互 `ICredentialService` 保护，以及 `--no-plugin` 下 `source` 6 命令零明文输出。 |
| A10 | M3 | **通过** | `Dotrack.Plugins.Tests`（`NuGet` 8×2）覆盖本地目录源与真实 loopback HTTP NuGet V3 私有源：Basic/PAT、API Key、Bearer 认证真实 HTTP 安装升级、`401`/`403` 精准诊断且零明文/Base64 泄露、SemVer2 稳定/`--prerelease`/`--version`/`--no-cache`、`plugin upgrade` 单插件与 `--all`（跳过 `Linked`）、篡改版 `2.0.0` SHA-256 拦截并完整回滚保留 `1.0.0`，以及 `plugin uninstall` 清理历史版本目录与孤儿缓存。 |
| A11 | M3 | **通过** | `Dotrack.Plugins.Tests`（`Diagnostics` 4×2）与 `Dotrack.Host.Tests`（`Doctor` 4×2 真实子进程 E2E）验证 `dotrack doctor` 零 `PluginLoadContext` 加载，检出健康环境（`0`）、POSIX `0600` 过宽 `Warn`（常规 `0` / `--strict` 返 `1`）、损坏 `config.json` 与损坏激活 Profile 仍输出干净 JSON 并返 `1`、篡改插件 SHA-256、漂移 `command-index.json`、不可达/`401` loopback 源（含短超时与 `--skip-network` 跳过）、`degraded` 插件及修复指引，非法 `--timeout` 返 `2`。 |
| A12 | M4 | **通过** | `Dotrack.Core.Tests`（85×2）、`Dotrack.Plugins.Tests`（57×2）与 `Dotrack.Host.Tests`（16×2）验证 PowerShell/Bash/Zsh 自动补全脚本与 `__complete` 零 ALC 加载动态补全（零 `System.CommandLine` 公开泄露）、`plugin init` 生成双目标工程真实 `dotnet pack` + 安装运行、`config get/list` 敏感项默认固定掩码与 `--reveal` 开关，以及 `samples/MinimalPlugin` 真实打包后在 `samples/WhiteLabelHost`（`acme`）双目标安装执行与 `doctor` 全绿。 |
| A13 | M4 | **通过** | `README.md`、`docs/plugin-development.md`、`docs/private-sources-and-ops.md`、`docs/architecture.md`、`docs/roadmap.md` 与实际 `--help`/源码一致；`Directory.Build.props` 配置 `PackageReadmeFile` 使 `scripts/pack-release.sh` 严格产出 5 主包且 **0 Warning / 零 `"missing a readme"` 提示**；`.github/workflows/ci.yml` 覆盖 Linux/Windows/macOS 双 LTS 矩阵；实跑 `bash scripts/verify-e2e.sh` 在全新隔离临时环境经 `dotnet tool install Dotrack.Host` 跑通 8 步端到端闭环（总耗时 **16s**，远低于 5 分钟目标）。 |

## Check results / 检查结果

环境：Windows 11 (`win-x64`)，.NET SDK `10.0.405`（另装 `8.0.428`），运行目标 `.NET 8.0.34` 与 `.NET 10.0.16`，Git Bash。

| 命令或检查 | 实际结果 |
| --- | --- |
| `dotnet build Dotrack.sln -c Release` | 退出码 `0`；`Build succeeded. 0 Warning(s), 0 Error(s)`（9 项目 × `net8.0`/`net10.0`） |
| `dotnet test Dotrack.sln -c Release --no-build` | 退出码 `0`；全绿 **430/430**（`Abstractions` 57×2、`Core` 85×2、`Plugins` 57×2、`Host` 16×2） |
| `dotnet build Dotrack.sln -c Debug` | 退出码 `0`；`Build succeeded. 0 Warning(s), 0 Error(s)` |
| `dotnet test Dotrack.sln -c Debug --no-build` | 退出码 `0`；全绿 **430/430**（`Abstractions` 57×2、`Core` 85×2、`Plugins` 57×2、`Host` 16×2，并发零抖动） |
| `bash scripts/pack-release.sh --skip-tests --output <temp>` | 退出码 `0`；**0 Warning 且零 `"missing a readme"` 提示**，严格产出 5 个主包 `Dotrack.{Abstractions,Core,Plugins,Sdk,Host}.0.1.0.nupkg` 并输出 SHA-256（无 `samples`/`TestPlugins` 混入，临时目录已清理） |
| `bash scripts/verify-e2e.sh` | 退出码 `0`；全新隔离环境 8 步闭环（真实 `dotnet tool install Dotrack.Host` → `plugin init` → 双目标 `dotnet pack` → `source add` → `plugin install` → 运行 `text`/`json` → `config` 掩码/`--reveal` → `completion` → `doctor` `"healthy": true`）实测 **16s** 一次通过 |
| `git diff --check` | 退出码 `0`；无空白字符错误；`samples/` 与 `tests/TestPlugins/` 零 `bin`/`obj` 残留，仓库根无 `artifacts/` |
| `src/**/*.cs` 静态检索 `GetEntryAssembly`/`Process.Start` | 0 处代码违例；`Dotrack.Abstractions` 零解析库/NuGet 引用；`Dotrack.Core` 公开 API 零 `System.CommandLine` 泄露；`Dotrack.Plugins` 零反向依赖 `Core`/`Host`/`Sdk`/`System.CommandLine` |

### 跨 OS 实机 GitHub Actions CI 结果（Run `#49747571127`）

- 触发分支与提交：`ci/cross-os-verify` @ `d15364a89b484eb86b72b85821a25b845c2900ed`
- 运行链接：`https://github.com/leoninew/dotrack/actions/runs/49747571127`
- 三端实机验证均未发现 `src/` 产品源码缺陷；前两轮暴露并已修复的 3 项跨 OS 边界全部属于 CI/脚本/测试夹具（`d5fd87e` LF 与脚本可执行位及 macOS `TMPDIR` 规范化、`b1d746a` Linux 大小写敏感 `NuGet.config` 与 macOS Bash 3.2 空数组展开、`d15364a` 并发 xUnit 零 ALC 隔离断言与假插件打包进程级缓存/限流）：

| GitHub Actions Runner | 状态 | 总耗时 | 验证内容 |
| --- | --- | --- | --- |
| `macos-latest` | **通过** | 1m 38s | .NET 8/10 SDK → `dotnet build -c Release` (0W/0E) → `dotnet test` (430/430) → `scripts/pack-release.sh` (5 主包) → `scripts/verify-e2e.sh` (9s) |
| `ubuntu-latest` | **通过** | 5m 19s | 同上 + `scripts/verify-e2e.sh` (17s) + 上传 `dotrack-nupkgs` 制品（4.79 MB，含 5 主包与 `SHA256SUMS.txt`） |
| `windows-latest` | **通过** | 6m 10s | 同上 + `scripts/verify-e2e.sh` (22s) |

## Risks and conclusion / 风险与结论

- **全项目验收结论**：里程碑 M1–M4（`T01`–`T12`）、意图验收标准 `A01`–`A13` 及 Linux / macOS / Windows 三端双 LTS 实机 GitHub Actions CI **100% 全部通过**，Dotrack CLI 平台底座达到首个对外可用与可发布基线。
- **已知环境边界与后续演进建议**：
  - macOS Keychain / Linux Secret Service 已预留 `ISystemKeyring` 扩展点（无头环境默认安全拒绝明文并引导 `env:`），后续如需原生桌面 Keyring 后端可直接注入实现类而不破坏既有契约。
  - 当前 `ci/cross-os-verify` 已完成三端实机闭环，按用户授权合入主分支 `develop` 并推送远端；如需后续建立 `main` 分支、切首个发行标签 `v0.1.0` 或将仓库切换为公开，可按发布节奏单独推进。
