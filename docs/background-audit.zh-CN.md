[English](background-audit.md) | 简体中文

# 前代原型复盘：`devcloud-cli` 与 `pomelo-cli`

本文档汇总 `Dotrack` 立项前对两代归档原型源码的调研实证，作为架构决策与防踩坑依据。

- 一代原型：`<archive>/devcloud-cli`
- 二代尝试：`<archive>/pomelo-cli`

## 1. 一代原型 `devcloud-cli` 核心原理与缺陷

### 原版运行链路
- **宿主（`DevCloud.Cli.HostApp`）**：`Host.CreateDefaultBuilder()` 叠加 `appsettings.json` → `appsettings.{ENV}.json` → `~/.<entryAssemblyName>/appsettings.custom.json` → `DC_*` 环境变量；在 `ConfigureServices` 中调用 `AddPluginSupport()` 加载插件；在 `ApplicationHostedService.StartAsync` 中构建命令树并执行。
- **命令框架（`DevCloud.Cli`）**：封装 `Microsoft.Extensions.CommandLineUtils 1.1.1`，通过 `[Command]`/`[CommandArgument]`/`[CommandOption]` 与 `Command<TParent>` 声明命令树，执行前由 `CommandFacade` 反射绑定并走 `DataAnnotations` 校验。
- **插件系统（`DevCloud.Cli.Plugin`）**：在用户目录维护 5 行虚拟 `<EntryAssemblyName>.Plugin.csproj`，通过 `Process.Start("dotnet", "add/remove/list package ...")` 管理 NuGet 包，再往 `<PackageReference>` XML 写扩展属性 `Source`/`Assembly`；启动时用 `McMaster.NETCore.Plugins`（`PreferSharedTypes=true`）按硬编码路径 `<PackageDir>/<name>/<ver>/lib/net6.0/<assembly>` 加载 DLL 并反射调用 `ServiceCollectionExtensions.ConfigureCommands(IServiceCollection)`。

### 源码实证缺陷
1. **退出码被吞**：`Program.Main` 返回 `Task` 而非 `Task<int>`，`StartAsync` 返回 `Task.FromResult(result)` 向上转型丢弃非零退出码。
2. **故障隔离缺失与假开关**：插件加载无异常隔离，单插件异常即瘫痪整个 CLI（包括 `plugin uninstall`）；`--no-plugin` 在 `StartAsync` 才声明（晚于 `ConfigureServices` 加载插件）且从未读取，说明注释还错写环境变量前缀 `PC_NO_PLUGIN`。
3. **启动反模式**：`LoadPlugins` 克隆并提前 `BuildServiceProvider()`；`ConfigureCommands` 未传 `IConfiguration`（`PluginResolver.Loading` 接收了参数却未传递），导致各插件各自再次 `BuildServiceProvider()`；`CommandService` 注入 `IEnumerable<ICommand>` 全量预实例化所有插件命令。
4. **插件分发脆弱**：强依赖本机 `.NET SDK` 子进程；参数用空格拼接未转义；仅 `ExitCode != 0 && stderr.Length > 0` 才报错（忽略写到 stdout 的错误）；`.nuspec` 硬编码打包 `bin/Debug/net6.0/**`；无 Manifest、无宿主 API 兼容校验、无本地直连调试。
5. **底层解析库过时与契约泄露**：依赖 2017 年停维的 `Microsoft.Extensions.CommandLineUtils 1.1.1`，并将 `CommandLineApplication` 直接暴露在 `ICommand.Configure(...)` 中；无 `CancellationToken`；父命令默认执行静默返回 `0`。
6. **参数绑定缺陷**：仅支持 `string`/`bool`/`List<string>`；校验放行 `string[]` 但绑定时直接赋 `List<string>` 导致运行期类型异常；位置参数依赖不稳定的反射顺序；校验异常错报为 `CommandFacade` 类名；无重名命令冲突检测。
7. **配置与边界污染**：用户目录硬绑定 `EntryAssemblyName`（`HostApp`→`HostApp2` 导致配置和插件失联）；契约包混入图/XML/BOM 工具；`HostApp` 残留硬引用 `StoragePlugin`；`Plugin.Tests` 与 `HostApp.Tests` 均为 0 测试文件。

## 2. 二代尝试 `pomelo-cli` 的演进与停滞原因

### 值得继承的设计
- 拆分为 `PomeloCli`（SDK）、`PomeloCli.Plugins`（运行时）、`PomeloCli.Host`（全局工具），同时支持三种用法：直接使用全局 CLI、开发插件并发布 NuGet、引用底座构建自定义白标宿主。
- 改用独立包缓存目录（`~/.<host>/nuget` + 独立 `nuget.config`），不污染全局 `~/.nuget/packages`。
- 支持本地 `.nupkg` 离线安装（`-n|--nupkg`）及基于 BaGet 的本地私有 NuGet 测试环境。
- 修复了 `Task<int> Main` 退出码传播、显式 `[Argument(0)]` 顺序和 `CancellationToken` 支持。

### 导致未完成的关键瓶颈
1. **仍未摆脱虚拟 `Plugin.csproj` + `dotnet` 子进程**：首次初始化需执行“先 `dotnet add` 再 `dotnet remove` 基础包然后 `dotnet restore`”的脆弱预热流程（`Preferences.cs`）；`Version.Parse` 遇 prerelease 崩溃；频繁受 `NU1102` HTTP 缓存干扰。
2. **手工 MSBuild 打包 Hack 导致复杂依赖失效**：插件 `.csproj` 需拷贝数十行 `AddPackDependencies` 目标把 `RuntimeCopyLocalItems` 塞入 `_PackageFiles`，丢失 `.deps.json` 与原生/运行时资产，致使 `Refit` 等库不可用（其 README 明确记录为已知问题）。
3. **运行期与产品化仍不完整**：继续使用 `PreferSharedTypes=true` + 全量启动加载；`ConfigCommand` 仅为返回 `0` 的空壳；缺乏命令索引懒加载、故障隔离与端到端契约测试。

## 3. Dotrack 的根治映射

| 历史痛点 | Dotrack 对应方案 |
| --- | --- |
| 虚拟 `Plugin.csproj` + `dotnet` 子进程 | `NuGet.Protocol` 原生客户端 + `plugins.json` 注册表 + 原子事务安装 |
| 手写 `.nuspec` / MSBuild Hack 丢 `.deps.json`（Refit 失效） | `Dotrack.Sdk` 自动 MSBuild 目标生成 `dotrack-plugin.json` 并打包 `.deps.json` 与运行时/原生资产 |
| `PreferSharedTypes=true` 隐式版本冲突 | 原生 `AssemblyLoadContext` + `AssemblyDependencyResolver` + 最小显式共享契约白名单 |
| 全量加载插件 + 多次 `BuildServiceProvider()` | Manifest 命令索引缓存 + 按需懒加载 + 显式 `IPluginBuilder` 注入 `IConfiguration` |
| 单插件坏导致宿主瘫痪 / `--no-plugin` 无效 | 启动前早解析 `--no-plugin` + 插件级异常降级隔离（`degraded`） |
| 公共契约泄露底层解析库 | `Dotrack.Abstractions` 零解析器依赖，底层解析器完全封装于 `Dotrack.Core` |
