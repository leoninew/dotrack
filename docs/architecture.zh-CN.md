[English](architecture.md) | 简体中文

# Dotrack 架构设计

状态：**已实现并通过 M1–M4 及 `v0.0.4`（`HostApiVersion 0.2`）全量双目标验收（`net8.0;net10.0`）**

关联文档：[README](../README.zh-CN.md) · [插件开发手册](plugin-development.zh-CN.md) · [私有源与运维指南](private-sources-and-ops.zh-CN.md) · [范围边界与演进路线图](roadmap.zh-CN.md) · [前代原型复盘](background-audit.zh-CN.md) · [仓库开发约定](../AGENTS.zh-CN.md)

## 1. 架构目标与核心约束

Dotrack 是面向现代 .NET 双 LTS（`net8.0` 与 `net10.0`）的模块化、插件化 CLI 平台底座。本设计直接针对两代归档原型（`devcloud-cli` / `pomelo-cli`）的实证缺陷制定，执行以下硬约束：

- **双目标框架支持**：核心库、SDK、运行时、全局工具与测试套件统一覆盖 `net8.0;net10.0`；构建环境使用 .NET 10 SDK（`global.json` 需使用合法 feature band 版本 `10.0.100`，配合 `rollForward: "latestFeature"`）。
- **契约纯粹性**：`Dotrack.Abstractions` 禁止引用或泄露任何底层命令行解析库及 NuGet 客户端类型，不混入业务辅助工具类。
- **原生 NuGet 分发**：完全弃用虚拟 `Plugin.csproj` 与 `Process.Start("dotnet", ...)`，统一基于 `NuGet.Protocol` 与独立注册表实现原子化管理。
- **禁止提前构建 DI 容器**：插件注册入口 `IDotrackPlugin.Configure(IPluginBuilder)` 显式提供 `IConfiguration`、`IServiceCollection` 与宿主上下文，严禁在注册阶段克隆或调用 `BuildServiceProvider()`。
- **默认隔离与按需加载**：基于原生 `AssemblyLoadContext` + `AssemblyDependencyResolver` 隔离加载，仅共享最小显式契约白名单；通过 Manifest 命令索引实现零加载内置命令与单插件按需激活。
- **标准流与退出码契约**：`stdout` 仅输出业务结果（支持 `--output text|json`、`IOutputWriter.Flush()` 与 `ICommandStreams` 原始二进制流），日志与诊断一律输出至 `stderr`（支持 `logging:level` 分层配置）；严格传播 `0`（成功）、`1`（运行错误）、`2`（用法/参数校验错误）、`130`（取消中断），同时原样透传命令主动返回的任意 `0–255` 退出码。
- **可测试与无静态耦合**：路径、配置、文本/原始标准流（`ICommandStreams`）、插件机密存储（`ISecretStore`）、源凭据存储与插件加载器均面向接口注入，禁止硬编码 `Assembly.GetEntryAssembly()` 或在测试中静默回退至进程全局 `Console`。

## 2. 模块拓扑与仓库结构

### 2.1 5 个核心项目依赖拓扑

```text
               Dotrack.Abstractions (net8.0;net10.0)
               [纯契约层；仅依赖 ME.DI/Configuration/Logging.Abstractions 8.0.x]
                        ▲                       ▲
                        │                       │
        Dotrack.Core (net8.0;net10.0)   Dotrack.Plugins (net8.0;net10.0)
        [命令引擎(内封 System.CommandLine)  [Manifest / 注册表 / 命令索引 /
         分层配置 / 路径抽象 / 流与输出 /     ALC 隔离加载 / 故障降级 /
         DotrackHostBuilder + version/config] NuGet.Protocol + plugin/source/doctor]
                        ▲                       ▲
                        └───────────┬───────────┘
                                    │
                        Dotrack.Host (net8.0;net10.0)
                        [极薄 dotnet tool 入口: dotrack]

独立供插件项目引用（宿主不引用）：
Dotrack.Sdk ──► 传递提供 Dotrack.Abstractions + MSBuild .props/.targets + Manifest 静态扫描 Task
```

### 2.2 白标宿主复用设计

在 .NET 工具链中，设置 `<PackAsTool>true</PackAsTool>` 的项目产出 `DotnetTool` 包，不能被其他项目通过 `<PackageReference>` 作为类库引用。为同时支持“安装官方 `dotrack` 全局工具”与“引用 `Dotrack.*` 构建自定义白标宿主”：

- 可复用的宿主引导器（`DotrackHostBuilder`）、路径解析、5 层配置、输出流隔离与 `version`/`config` 内置命令沉淀在 `Dotrack.Core`；
- 插件运行时、`IPluginRuntime` 扩展注册以及 `plugin`/`source`/`doctor` 内置命令沉淀在 `Dotrack.Plugins`；
- `Dotrack.Host` 仅保留极薄的 `Program.cs`（`Task<int> Main`、进程信号桥接、`dotrack` 品牌元数据配置），用于打包发布为 `dotnet tool`；
- 外部白标宿主仅需引用 `Dotrack.Core` + `Dotrack.Plugins`，通过 `DotrackHostBuilder` 指定应用名、环境变量前缀、主目录名和默认 NuGet 源即可组装。

### 2.3 仓库目录规划

```text
dotrack/
├── global.json                       # sdk.version: "10.0.100", rollForward: "latestFeature"
├── Directory.Build.props             # Nullable=enable, TreatWarningsAsErrors=true, Analyzers
├── Directory.Packages.props          # 中央包版本管理（含 TransitivePinning）
├── Dotrack.sln
├── docs/
│   ├── roadmap.zh-CN.md
│   ├── background-audit.zh-CN.md
│   ├── architecture.zh-CN.md         # 本文档
│   ├── plugin-development.zh-CN.md   # 插件开发、调试与打包手册
│   ├── private-sources-and-ops.zh-CN.md # 私有源、凭据、配置与运维手册
│   ├── usage/                        # 终端用户使用手册（中英双语）
│   ├── intent/                       # SpecFlow 意图记录
│   ├── plan/                         # SpecFlow 计划记录
│   ├── task/                         # SpecFlow 子任务记录
│   └── verification/                 # SpecFlow 验证记录
├── src/
│   ├── Dotrack.Abstractions/         # Commands/, Output/, Security/, Plugins/, Host/
│   ├── Dotrack.Core/                 # Commands/, Parsing/, Execution/, Output/, Security/, Configuration/, Completion/, Hosting/
│   ├── Dotrack.Sdk/                  # build/Dotrack.Sdk.{props,targets}, Tasks/
│   ├── Dotrack.Plugins/              # Manifest/, Registry/, Loading/, Installation/, Sources/, NuGet/, Diagnostics/, Scaffolding/, Commands/
│   └── Dotrack.Host/                 # Program.cs, DotrackApplication.cs (ToolCommandName=dotrack)
├── tests/
│   ├── Dotrack.Abstractions.Tests/   # 契约纯度反射断言与类型边界测试
│   ├── Dotrack.Core.Tests/           # 命令引擎、参数绑定、冲突检测、校验、流隔离、配置脱敏与补全单测
│   ├── Dotrack.Plugins.Tests/        # Manifest、注册表、ALC 隔离、降级、NuGet 私有源、脚手架与诊断测试
│   ├── Dotrack.Host.Tests/           # 双目标真实子进程 E2E 与 samples/ 端到端测试
│   └── TestPlugins/                  # 测试用假插件（不入 Dotrack.sln，不随发行包发布）
├── samples/                          # 最小插件（MinimalPlugin）与自定义白标宿主（WhiteLabelHost）示例
├── scripts/                          # 统一打包脚本（pack-release.sh）与全新环境闭环验证脚本（verify-e2e.sh）
└── .github/workflows/                # 跨平台（Linux/Windows/macOS）双目标 CI 流水线
```

## 3. 命令引擎与底层解析库封装

### 3.1 解析库选型结论

选用 **`System.CommandLine` 2.0 稳定版（GA）** 作为底层命令解析内核，且**严格封装为 `Dotrack.Core` 的内部实现**。

| 评估维度 | `System.CommandLine` 2.0（选定） | `McMaster.Extensions.CommandLineUtils` 5.x |
| --- | --- | --- |
| 官方定位与维护 | 微软官方 GA（与 .NET 10 同步稳定，也是 `dotnet` CLI 底座） | 社区个人轻量维护 |
| 流隔离与可测试性 | `InvocationConfiguration.Output`/`Error` 原生接受 `TextWriter`，零 `Console` 耦合 | 需自行封装 `IConsole` 适配 |
| 取消与中断 | `ProcessTerminationTimeout` 原生桥接 `SIGINT`/`SIGTERM` 至 `CancellationToken` | 需手工桥接信号与退出码 |
| Shell 自动补全 | 内置 `ParseResult.GetCompletions()`（已于 `Dotrack.Core/Completion/` 封装为 `completion`/`__complete`） | 无内置补全协议 |
| 契约隔离成本 | 低阶原语（`Command`/`Option<T>`/`Argument<T>`/`SetAction`）纯粹克制 | 特性绑定强耦合自身类型，隔离后优势丧失 |

### 3.2 契约零泄露与行为校正

1. **零泄露门禁**：`Dotrack.Abstractions` 仅声明 Dotrack 自有特性与接口（`[Command]`、`[Option]`、`[Argument(Order = ...)]`、`ICommand`、`CommandBase`、`CommandBase<TParent>`、`ICommandContext`、`ExitCodes`、`OutputFormat`、`IOutputWriter`、`ICommandStreams`、`ISecretStore`、`SecretStoreOptions`、`SecretStoreException`），并由 `Dotrack.Abstractions.Tests` 通过反射检查程序集引用，禁止出现 `System.CommandLine` 或 `NuGet.*`。
2. **退出码规范校正**：
   - `System.CommandLine` 默认对解析错误返回 `1` 且内置异常处理器会吞掉部分异常语义；
   - `Dotrack.Core` 强制关闭 `InvocationConfiguration.EnableDefaultExceptionHandler = false`，并在执行包装层实施统一映射：
     - `ParseResult.Errors.Count > 0`、参数转换失败、`DataAnnotations` / `IValidatableObject` 校验失败、`CommandUsageException` → 格式化错误写至 `stderr`，返回 **`2`**；
     - `OperationCanceledException`（含 `Ctrl+C` / `SIGINT` / `SIGTERM` 触发）→ 返回 **`130`**；
     - 其余未捕获异常 → 写诊断错误至 `stderr`（`--verbose` 输出完整堆栈），返回 **`1`**；
     - 命令正常返回 → 原样透传命令返回值（成功为 **`0`**；包装/转发型命令可返回任意 **`0–255`** 自定义退出码如 `42`、`127`、`255`，由宿主准确传播至 OS 进程退出码）。
3. **默认帮助与版本覆盖**：
   - 替换 `RootCommand` 默认 `VersionOption`，改由统一 `version` 命令与 `--version` 选项实现（支持 `--output text|json`）；
   - 无自身执行逻辑的父命令（仅承载子命令的分组节点）被直接调用时自动输出该节点帮助文档至 `stdout` 并返回 `0`。

### 3.3 全局选项防冲突与 `devcloud-cli` 能力对等约束

经对前代原型 `devcloud-cli` 底座及全部 12 个业务插件源码实证核查，命令引擎需满足以下全部能力与边界约束：

- **全局选项防撞车规则**：
  - 宿主全局选项（`--output`、`--profile`、`--verbose`、`--no-plugin`）**一律不占用单字母短选项**（除 `-h`/`-?` 帮助外，绝不抢占 `-o`/`-p`/`-v`，避免与业务命令常见的 `-o|--output` 文件路径或 `-o|--overwrite` 覆盖开关冲突）。
  - 宿主全局输出格式同时提供 `--output`、同义长别名 `--output-format` 与环境变量 `DOTRACK_OUTPUT`。
  - **子命令局部遮蔽**：当某插件子命令自身显式声明 `--output`（例如 `curl --output out.bin`）时，允许该子命令的局部 `--output` 优先遮蔽宿主全局 `--output` 而不报错；此时用户仍可通过 `--output-format json` 或 `DOTRACK_OUTPUT=json` 指定宿主输出格式。
- **多级命令树**：支持通过 `CommandBase<TParent>`（或 `[ParentCommand]`）声明任意深度嵌套子命令，并支持 `IPluginBuilder` 编程式流式注册；注册期执行同层重名命令、命令别名冲突与同命令内选项别名冲突检测。
- **位置参数与显式顺序**：`[Argument(Order = ...)]` 强制显式序号，注册期校验不得重复或为负，多值变长位置参数（`T[]` / `IReadOnlyList<T>`）仅允许位于最大 `Order` 末尾。
- **选项语义与语法边界**：
  - 支持开关选项（`bool`）、单值选项（强类型：`string`、数值、枚举、`Guid`、`TimeSpan`、`DateTimeOffset`、`Uri`、`FileInfo`/`DirectoryInfo`、可空类型与默认值）及多值选项（重复传参如 `-H "A:1" -H "B:2"`）；
  - 多值选项强制设置 `AllowMultipleArgumentsPerToken = false`，确保紧随其后的位置参数（如 `curl -H "A:1" https://example.com`）不会被误吞；
  - 选项别名区分大小写（`-O` 与 `-o`、`-u` 与 `-U` 互不冲突），冲突检测统一使用 `StringComparer.Ordinal`；
  - 支持多字母单横杠短别名（如 `-pv|--product-version`、`-fv`、`-sv`）与 `"-k|--key"` 管道模板写法（解析模板时自动 `.Trim()`），同时保留未冲突短选项的 POSIX 组合能力（如 `-rq`）；
  - 通过可空属性与 `ICommandContext.HasOption(string name)` 等价替代旧版 `CommandContainer.GetOption(...).HasValue()`；
  - 可选开启 `[Command(AllowUnmatchedTokens = true)]`，通过 `ICommandContext.UnmatchedTokens` 承接透传参数。
- **`--` 透传分隔符契约**：
  - `Stage0ArgumentParser` 遇 `--` 立即停止早解析，确保 `--` 之后的 `--no-plugin`/`--help`/`-h`/`--version`/`--output`/`--output-format`/`--profile`/`--verbose` 绝不触发宿主引导开关；
  - `CommandEngine`（`System.CommandLine` 2.0）将 `--` 之后全部 token（含宿主保留选项、未知参数及嵌套 `--`）原样传递至目标命令执行体（`[Command(AllowUnmatchedTokens = true)]` 对应 `ICommandContext.UnmatchedTokens`，或末尾变长 `[Argument]` 集合），绝不触发宿主帮助或版本截胡；`--` 之前的宿主全局选项（如 `dotrack <cmd> --output json -- --help`）仍正常生效。
- **标准输入、原始二进制流与显式刷新（`ICommandStreams` / `IOutputWriter.Flush()`）**：
  - `Dotrack.Abstractions.Output.ICommandStreams` 提供 `StandardInput`（`TextReader`）、重定向探测（`IsInputRedirected` / `IsOutputRedirected` / `IsErrorRedirected`）及原始字节流（`OpenStandardInput()` / `OpenStandardOutput()` / `OpenStandardError()`），同时暴露于 `ICommandContext.Streams` 并注册于 DI；
  - `IOutputWriter.Flush()` 显式刷新 `StandardOutput` 与 `StandardError`，用于长驻/流式输出以及在同一调用内从文本输出切换至原始二进制流写入前防止缓冲错序（同一调用建议文本与原始流二选一，避免交错读取 `StandardInput` 与 `OpenStandardInput()`）；
  - 默认运行态使用 `ConsoleCommandStreams`；当测试或白标宿主通过 `DotrackHostBuilder.UseStandardInput(...)` / `UseStandardStreams(...)` / `UseStandardOutput(...)` / `UseStandardError(...)` 注入自定义流/writer 时自动启用 `InjectedCommandStreams` 桥接，绝不回退泄露至进程全局 `Console`。
- **校验与精确归因**：执行前运行 `Validator.ValidateObject(command, context, validateAllProperties: true)`，原生触发 `DataAnnotations` 与 `IValidatableObject` 跨字段组合校验，错误消息精准归因到命令名与参数/选项名。

### 3.4 三阶段路由与懒加载协同

```text
args ─► Stage 0（启动早解析）
          ├─ 识别 --no-plugin / DOTRACK_NO_PLUGIN=1|true、--profile、--output/--output-format、--verbose
          └─ 若命中 --no-plugin：完全跳过插件索引与插件运行时初始化

     ─► Stage 1（内置命令 + 索引级占位路由）
          ├─ 注册内置命令：version / config / source / plugin / doctor
          ├─ 从 <DataDir>/command-index.json 为启用的插件注册轻量顶层占位命令（不创建 ALC）
          └─ 若执行 --help / version / config / source / plugin / doctor → 直接执行（零插件加载）

     ─► Stage 2（按需单插件激活）
          ├─ 首命令词命中某已启用插件的顶层命令（含 dotrack <plugin-cmd> --help）
          ├─ 仅创建该单个插件的 PluginLoadContext，执行 IDotrackPlugin.Configure(IPluginBuilder)
          ├─ 将占位节点替换为该插件的完整命令子树，构建最终 DI ServiceProvider 并交由 System.CommandLine 解析执行
          └─ 若加载或校验失败 → 标记为 degraded，向 stderr 输出可定位修复指引并返回非零退出码
```

## 4. 宿主与插件 ALC 共享契约白名单与隔离策略

### 4.1 显式共享白名单（默认隔离）

摒弃 `PreferSharedTypes=true`，仅对跨越宿主-插件调用边界的 **5 个程序集** 强制委托至 `AssemblyLoadContext.Default`：

| 序号 | 程序集名称 | 共享理由 |
| --- | --- | --- |
| 1 | `Dotrack.Abstractions` | 插件入口、命令模型、上下文、输出与退出码公共契约 |
| 2 | `Microsoft.Extensions.DependencyInjection.Abstractions` | 插件 `Configure(IPluginBuilder)` 向宿主 `IServiceCollection` 注册服务 |
| 3 | `Microsoft.Extensions.Configuration.Abstractions` | 宿主向插件传入分层 `IConfiguration` |
| 4 | `Microsoft.Extensions.Logging.Abstractions` | 插件注入宿主 `ILogger<T>` / `ILoggerFactory`（输出至 `stderr`） |
| 5 | `Microsoft.Extensions.Primitives` | `IConfiguration.GetReloadToken()` 签名直接暴露 `IChangeToken`，须与 Configuration Abstractions 共享防类型身份分裂 |

**明确隔离（不进入白名单）**：`Dotrack.Core`、`Dotrack.Plugins`、`Dotrack.Host`、`System.CommandLine`、`NuGet.*`、`Microsoft.Extensions.*` 各实现包（含 `Microsoft.Extensions.Http` / `Options`），以及 `Refit`、`Newtonsoft.Json`、`Polly`、`Spectre.Console` 等全部第三方库，均由各插件在其专属 ALC 内独立加载。

### 4.2 `PluginLoadContext` 解析顺序

1. **白名单优先**：若请求的 `AssemblyName.Name` 命中上述 5 个白名单（`OrdinalIgnoreCase`），直接返回 `AssemblyLoadContext.Default.LoadFromAssemblyName(assemblyName)`（即使插件包意外携带了副本也绝不双份加载）。
2. **插件独立依赖**：未命中白名单时，调用 `AssemblyDependencyResolver.ResolveAssemblyToPath(assemblyName)`（解析插件同级 `<Plugin>.deps.json`）；命中则调用 `LoadFromAssemblyPath(path)` 在当前插件 ALC 隔离加载。
3. **BCL 回退**：`.deps.json` 未命中时返回 `null`，交由 CLR 回退至 `Default` ALC 加载 `.NET` 共享框架 BCL（`Microsoft.NETCore.App`）。
4. **原生库隔离**：重写 `LoadUnmanagedDll`，优先经 `AssemblyDependencyResolver.ResolveUnmanagedDllToPath(name)` 加载插件 `runtimes/<rid>/native/` 原生库；未命中则返回 `IntPtr.Zero` 回退系统查找。
5. **可回收选项**：CLI 正常单命令进程默认 `isCollectible: false` 避免第三方静态缓存兼容陷阱；构造函数保留 `isCollectible` 参数供测试与长驻白标宿主按需启用。

### 4.3 双目标兼容与 `hostApiVersion` 协商

- **抽象版本下界**：`Dotrack.Abstractions` 在 `net8.0` 与 `net10.0` 目标均以 `Microsoft.Extensions.*.Abstractions` / `Primitives` **`8.0.x`** 为最低 LTS 契约下界。基于 .NET 强签名程序集向上兼容机制，`net10.0` 宿主加载的 `10.0.x` 抽象可安全承接针对 `net8.0` 编译的插件，而 `net8.0` 宿主不会被强加 10.x 传递依赖。
- **API 兼容判定**：
  - `0.x` 孵化阶段：要求 `plugin.hostApiVersion` 与宿主 `HostApiVersion` 的 `Major.Minor` 严格一致（当前 `HostApiVersion.Current` 为 `0.2`，`0.2` 仅兼容 `0.2`）；
  - `1.0+` 正式阶段：遵循 SemVer，要求 `Major` 一致且 `host.ApiVersion >= plugin.hostApiVersion`；
  - 不兼容插件在 `plugin install` 阶段直接拒绝，运行期在创建 ALC 前即拦截并标记为 `degraded (incompatible-api)`。
- **故障降级隔离**：单插件缺失文件、Manifest 损坏、校验和不匹配、API 不兼容或初始化抛异常，仅将该插件状态标记为 `degraded` 并记录诊断原因，绝不阻断宿主启动、`plugin uninstall`、`doctor` 及其他健康插件执行。

## 5. 插件 `.nupkg` 布局、`Dotrack.Sdk` 与 Manifest 规范

### 5.1 `.nupkg` 包内目录布局

采用专属载荷目录 **`dotrack/<tfm>/`** 并声明自定义 NuGet 包类型 **`<PackageType>DotrackPlugin</PackageType>`**（参照 `DotnetTool` 的 `tools/<tfm>/any/` 模式），而不将 `.deps.json`、第三方依赖 DLL 与 `runtimes/` 塞入 `lib/<tfm>/`，从而彻底消除 `NU5100`/`NU5128` 打包警告、避免多目标 `runtimes/` 相对路径错位，并防止外部 .NET 项目误将其作为普通类库 `PackageReference`。

```text
<PackageId>.<Version>.nupkg
├── <PackageId>.nuspec                  # PackageType=DotrackPlugin; SuppressDependenciesWhenPacking=true
├── dotrack-plugin.json                 # 包根 Manifest（元信息、TFM 映射、顶层命令摘要、SHA256 校验）
└── dotrack/
    ├── net8.0/                         # EnableDynamicLoading=true 输出单元（剔除 5 个白名单 DLL）
    │   ├── <PluginAssembly>.dll
    │   ├── <PluginAssembly>.deps.json  # AssemblyDependencyResolver 完整依赖图（原生支持 Refit 等库）
    │   ├── <Dependency>.dll
    │   └── runtimes/
    │       ├── win-x64/native/...
    │       ├── linux-x64/native/...
    │       └── osx-arm64/native/...
    └── net10.0/
        ├── <PluginAssembly>.dll
        ├── <PluginAssembly>.deps.json
        ├── <Dependency>.dll
        └── runtimes/...
```

### 5.2 `Dotrack.Sdk` 自动化机制（已实现）

插件项目仅需引用 `Dotrack.Sdk`，无需手写 `.nuspec` 或复制 MSBuild 打包脚本：

1. **自动构建属性（`build/Dotrack.Sdk.props`）**：默认开启 `<EnableDynamicLoading>true</EnableDynamicLoading>`、`<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>`、`<IncludeBuildOutput>false</IncludeBuildOutput>`、`<SuppressDependenciesWhenPacking>true</SuppressDependenciesWhenPacking>` 及 `<PackageType>DotrackPlugin</PackageType>`。
2. **白名单自动剥离**：自动标记 5 个宿主共享白名单程序集不作为插件运行资产打包。
3. **只读静态扫描 MSBuild Task（`System.Reflection.MetadataLoadContext`）**：在构建与打包期只读分析编译产物（**不执行插件任何代码**），自动完成：
   - 校验存在且仅存在 1 个公开非抽象 `IDotrackPlugin` 实现类型；
   - 扫描顶层 `[Command]`（及可选程序集级命令声明特性）并校验无重名顶层命令；
   - 校验插件未错误引用宿主内部包（`Dotrack.Core` / `Dotrack.Plugins` / `Dotrack.Host`）；
   - 在每个 TFM 输出目录生成本地 `dotrack-plugin.json`（供 `dotrack plugin link <dir>` 直接挂载调试），并在 `dotnet pack` 时汇总多目标生成包根 `dotrack-plugin.json` 连同各 `dotrack/<tfm>/` 资产一并打包。

### 5.3 `dotrack-plugin.json` Manifest Schema v1

```json
{
  "schemaVersion": 1,
  "id": "Acme.Tools.MyPlugin",
  "version": "1.2.0-beta.1",
  "displayName": "My Plugin",
  "description": "Example Dotrack plugin.",
  "authors": ["Acme Team"],
  "hostApiVersion": "0.2",
  "minHostVersion": "0.0.2",
  "targets": {
    "net8.0": {
      "assembly": "dotrack/net8.0/Acme.Tools.MyPlugin.dll",
      "depsFile": "dotrack/net8.0/Acme.Tools.MyPlugin.deps.json",
      "entryType": "Acme.Tools.MyPlugin.MyPluginEntry",
      "sha256": "<hex-sha256>"
    },
    "net10.0": {
      "assembly": "dotrack/net10.0/Acme.Tools.MyPlugin.dll",
      "depsFile": "dotrack/net10.0/Acme.Tools.MyPlugin.deps.json",
      "entryType": "Acme.Tools.MyPlugin.MyPluginEntry",
      "sha256": "<hex-sha256>"
    }
  },
  "commands": [
    {
      "name": "deploy",
      "aliases": ["dep"],
      "description": "Deploy artifacts to target environment."
    }
  ],
  "checksum": {
    "algorithm": "SHA256",
    "filesHash": "<deterministic-payload-sha256>"
  }
}
```

- **路径约定**：`targets.<tfm>.assembly` 与 `depsFile` 均为相对于 `dotrack-plugin.json` 所在目录的正斜线相对路径；本地 `plugin link` 输出目录生成的 Manifest 只需填写同级相对文件名（如 `"Acme.Tools.MyPlugin.dll"`），运行时与安装包共用同一解析流程。
- **双目标 TFM 选择规则**：
  - 运行在 `net10.0` 的宿主：优先选用 `targets["net10.0"]`，若包内未提供则自动向下兼容 `targets["net8.0"]`；
  - 运行在 `net8.0` 的宿主：仅选用 `targets["net8.0"]`（若包仅含 `net10.0` 则拒绝激活并明确提示需要 `.NET 10` 运行时）。
- **完整性校验**：`checksum.filesHash` 为所有载荷文件按规范相对路径（正斜线、Ordinal 升序）逐文件计算 SHA-256 后二次摘要；安装期强制校验 Manifest 的 `id`/`version` 与 `.nuspec` 一致。

### 5.4 注册表与原子安装事务（已实现）

- 目录布局：`<DataDir>/plugins.json`（插件注册表）、`<DataDir>/command-index.json`（顶层命令索引缓存）、`<DataDir>/plugins/<id>/<version>/`（版本化隔离解压目录）。
- 原子事务流程：下载/读取 `.nupkg` 至临时目录 → 解压至 staging 目录 → 校验 `.nuspec` / Manifest / `hostApiVersion` / SHA-256 / 顶层命令名冲突（禁止覆盖内置命令或与已有启用插件重名）→ 原子移动至目标版本目录并先写临时文件再原子替换 `plugins.json` 与 `command-index.json`；任意步骤失败自动清理 staging 目录并保持原版本不变。

## 6. 原生 NuGet 源管理与跨平台凭据策略（已实现）

### 6.1 源配置边界

- **Dotrack 托管源（`<ConfigDir>/sources.json`）**：通过 `dotrack source add/remove/list/enable/disable` 管理，默认仅包含公有 `nuget.org`（可禁用/删除），支持 NuGet V3/V2 公有与私有 Feed 及本地目录源，不修改用户全局 `NuGet.Config`。
- **离线 `.nupkg` 安装**：通过 `NuGet.Packaging.PackageArchiveReader` 直接解包校验，不依赖网络源。
- **标准 `nuget.config` 兼容**：默认关闭以避免机器全局源意外劫持；支持通过命令级 `--nuget-config <path>`、环境变量 `DOTRACK_NUGET_CONFIG` 或配置项 `plugins.useNuGetConfig=true` 启用 `NuGet.Configuration.Settings` 读取，支持 `%ENV%` 展开与 `NuGetPackageSourceCredentials_<Name>`。

### 6.2 认证协议支持

- **Basic / PAT**：构造 `NuGet.Configuration.PackageSourceCredential`，兼容 GitHub Packages、Azure Artifacts、Nexus、Artifactory、GitLab、Gitea、BaGet 等私有源。
- **API Key / Bearer Token**：通过内部 `DelegatingHandler` 注入 `X-NuGet-ApiKey`（可配自定义 Header 名）或 `Authorization: Bearer <token>`。
- **NuGet Credential Provider（可选）**：挂接标准 `CredentialService` 发现机制；默认非交互防止 CI 阻塞，仅传 `--interactive` 时允许交互认证。

### 6.3 跨平台凭据解析优先级（从高到低）

`sources.json` 严禁直接存储裸明文密码。凭据按以下确定性顺序解析：

1. **命令级安全输入**：`--password-stdin` 或 `--password-env <VAR>`（避免密码进入 Shell 历史与进程命令行参数）。
2. **Dotrack 约定环境变量（CI 首选，零落盘）**：`DOTRACK_SOURCE_<NORMALIZED_NAME>_USERNAME` / `_PASSWORD` / `_TOKEN` / `_API_KEY`（源名转大写，非 `[A-Z0-9]` 替换为 `_`），同时兼容 `NuGetPackageSourceCredentials_<Name>`。
3. **`sources.json` 环境变量引用（推荐落盘方式）**：如 `"secretRef": "env:CORP_NUGET_PAT"`。
4. **本机凭据存储（`ICredentialStore` 抽象）**：
   - **Windows**：使用 DPAPI（`ProtectedData`，`DataProtectionScope.CurrentUser`）加密写入 `<ConfigDir>/credentials.json`；
   - **macOS / Linux**：优先系统 Keychain / Secret Service；无头容器或 SSH 环境自动提示改用 `env:`，仅在用户显式指定 `--store-password-in-clear-text` 时写入 `<ConfigDir>/credentials.json` 并强制设置 POSIX `0600` 权限（启动读取时若权限过宽，向 `stderr` 发出安全警告）。
5. **标准 `nuget.config` 回退**：仅在启用 `nuget.config` 兼容模式时生效。

### 6.4 插件作用域隔离机密存储（`ISecretStore`，已实现）

为避免业务插件在 `config.json` 中明文存放敏感凭据，同时防止插件接触宿主 NuGet 源凭据，`Dotrack.Abstractions.Security` 提供纯契约 `ISecretStore`（`SetSecret` / `TryGetSecret` / `DeleteSecret` / `ListKeys`）、`SecretStoreOptions` 与 `SecretStoreException`，并同时通过 `ICommandContext.Secrets` 与 DI 单例向命令开放：

- **物理隔离与防路径遍历**：`Dotrack.Core` 默认实现 `CrossPlatformSecretStore` 按 `<ConfigDir>/secrets/<scope>.json` 独立落盘，与宿主 NuGet 源 `<ConfigDir>/credentials.json` 及明文 `config.json` 严格物理隔离；`scope` 强制校验 `^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$` 且拒绝 `..` 与路径分隔符，归一化为小写。
- **跨平台保护语义**：
  - **Windows**：使用 DPAPI（`ProtectedData`，`DataProtectionScope.CurrentUser`）加密后原子写入；
  - **macOS / Linux**：优先经由可注入的 `ISecretKeyring` 存取；当运行环境无可用 Keyring（含无头容器 / CI）时默认抛出 `SecretStoreException` 拒绝静默明文落盘，仅在调用方显式传入 `SecretStoreOptions { AllowClearTextFallback = true }` 时原子写入 POSIX `0600` 权限文件；读取时若检测到权限过宽，向 `stderr` 输出 `chmod 600` 安全告警。
- **可注入替换**：白标宿主与测试可通过 `DotrackHostBuilder.UseSecretStore(ISecretStore)` 替换默认实现。

## 7. 宿主路径抽象与 5 层分层配置

### 7.1 `IHostPaths` 跨平台路径策略

宿主主目录与程序集文件名彻底解耦，通过 `IHostPaths` 注入：

- **显式覆盖（优先）**：若设置环境变量 `DOTRACK_HOME`（白标宿主可自定义前缀），全部路径统一收敛于其下：
  - `ConfigDirectory` = `<DOTRACK_HOME>/config`
  - `DataDirectory` = `<DOTRACK_HOME>/data`（含 `plugins.json`、`command-index.json`、`plugins/`）
  - `CacheDirectory` = `<DOTRACK_HOME>/cache`
- **默认平台目录规范（未设 `DOTRACK_HOME` 时）**：
  - **Windows**：`%LOCALAPPDATA%/dotrack/{config,data,cache}`（回退 `%USERPROFILE%/.dotrack/...`）
  - **macOS**：Config/Data 位于 `~/Library/Application Support/dotrack/{config,data}`，Cache 位于 `~/Library/Caches/dotrack`
  - **Linux**：遵循 XDG Base Directory 规范（`$XDG_CONFIG_HOME/dotrack`、`$XDG_DATA_HOME/dotrack`、`$XDG_CACHE_HOME/dotrack`，分别回退至 `~/.config/dotrack`、`~/.local/share/dotrack`、`~/.cache/dotrack`）

用户可通过 `dotrack config path`（支持 `--output text|json`）查看当前解析出的全部目录路径及其生效来源。

### 7.2 5 层配置优先级与来源追踪

合并顺序由低到高（后者覆盖前者），同时记录每个键的生效来源供 `config get/list --show-source` 展示：

1. **Defaults**：宿主内置默认值（如 `output:format=text`、`activeProfile=default`）。
2. **Base Config**：`<ConfigDirectory>/config.json`。
3. **Active Profile**：`<ConfigDirectory>/profiles/<profile>.json`（当前 Profile 优先级：`--profile` > `DOTRACK_PROFILE` > `config.json` 中 `activeProfile` > `"default"`）。
4. **Environment Variables**：`DOTRACK_*`（`__` 映射嵌套层级，如 `DOTRACK_OUTPUT__FORMAT=json`）。
5. **CLI Global Options**：本次调用的显式全局选项（如 `--output json`、`--verbose`）。

内置 `config` 子命令：`get <key>`、`set <key> <value>`（支持批量 `k=v` 或键值对）、`unset <key>`、`list`（支持 `--show-source`、`--output text|json`、`--format table|env`）、`reset`、`path`。`config get` 与 `config list` 已对敏感键（`token`/`password`/`passwd`/`secret`/`apikey`/`connectionstring`/`privatekey`/`credential` 与独立词段 `pat`）默认输出固定掩码 `********`，并提供 `--reveal` 明文查看开关。

**日志级别配置（`logging:level`）**：`DotrackHostBuilder` 从合并配置读取 `logging:level`（环境变量 `DOTRACK_LOGGING__LEVEL`，白标宿主对应 `<PREFIX>LOGGING__LEVEL`），控制 `StderrLoggerProvider` 最低日志级别。默认值为 `Warning`，支持 `Trace`、`Debug`、`Information`、`Warning`、`Error`、`Critical`、`None`（大小写不敏感，拒绝纯数字）。非法值直接报错并返回退出码 `2`（`doctor` 诊断命令回退至 `Warning` 容错）。启用 `--verbose` 时保证最低级别不高于 `Debug`，同时不降级显式配置的 `Trace`。全部日志严格输出至 `stderr` 且每行写入后即时 `Flush()`，确保 `--output json` 管道纯净与长驻进程实时日志观测。

## 8. 工程基线与验证策略

- **`global.json` 基线**：已固定 `"version": "10.0.100"` 配合 `"rollForward": "latestFeature"`，保证 `.NET 10` SDK 构建 `net8.0;net10.0` 双目标。
- **中央包版本与严格编译**：`Directory.Packages.props` 统一锁定全部依赖版本（启用 `CentralPackageTransitivePinningEnabled=true`）；`Directory.Build.props` 强制 `Nullable=enable`、`TreatWarningsAsErrors=true`、`EnforceCodeStyleInBuild=true`、`EnableNETAnalyzers=true`。
- **双目标质量门禁**：每次里程碑验证均需执行以下命令且在 `net8.0` 与 `net10.0` 下 0 Warning 全绿：

```bash
dotnet build Dotrack.sln
dotnet test Dotrack.sln
```

- **契约与 E2E 保障**：
  - `Dotrack.Abstractions.Tests` 反射断言零解析库/NuGet 引用；
  - `Dotrack.Host.Tests` 同时针对 `net8.0` 与 `net10.0` 编译产物拉起真实子进程，验证退出码 `0`/`1`/`2`/`130` 与任意 `0–255` 自定义退出码透传、`ICommandStreams` 原始二进制 `stdin`→`stdout`/`stderr` 无损透传、`--` 参数透传、`DOTRACK_LOGGING__LEVEL` 与 `--output json` 管道纯净度、跨进程隔离插件 `ISecretStore` 持久化及 `--no-plugin` 早解析拦截。
