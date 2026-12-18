# Task / 子任务 T01：m1-solution-and-abstractions

最后修改时间: 2026-12-16 10:28:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T01`、方案修订 `r1`
- 交付与验收：修正 `global.json`，搭建双目标（`net8.0;net10.0`）5 核心项目 + 4 测试项目解决方案骨架，定稿 `Dotrack.Abstractions` 公共契约与纯度反射断言测试；覆盖意图验收编号 `A01`、`A02`
- 工作范围与直接依赖：
  - 可写范围：`global.json`、`Directory.Build.props`、`Directory.Packages.props`、`Dotrack.sln`、`src/Dotrack.Abstractions/**`、`tests/Dotrack.Abstractions.Tests/**`，以及 `src/Dotrack.{Core,Sdk,Plugins,Host}/*.csproj` 与 `tests/Dotrack.{Core,Plugins,Host}.Tests/*.csproj` 初始项目文件
  - 直接依赖：无（基于已确认架构基线 `docs/architecture.md`）
- 技术方案与检查：
  1. 将 `global.json` 中 `sdk.version` 由 `10.0.0` 修正为 `10.0.100`（保留 `rollForward: "latestFeature"`），确保本机 `.NET 10` SDK 正常加载。
  2. 调整 `Directory.Build.props`（区分测试项目、纯 MSBuild SDK 包与核心库项目的打包与 `InternalsVisibleTo` 设置）并在 `Directory.Packages.props` 集中锁定 M1 依赖版本：`Microsoft.Extensions.{DependencyInjection,Configuration,Logging}.Abstractions`（`8.0.x` 下界）、`System.CommandLine`（`2.0.x`）、`Microsoft.NET.Test.Sdk`、`xunit`、`xunit.runner.visualstudio` 等。
  3. 搭建 `Dotrack.Abstractions` 公共契约：
     - `Commands/`：`CommandAttribute`、`OptionAttribute`、`ArgumentAttribute(Order)`、`ParentCommandAttribute`、`ICommand`、`CommandBase`、`CommandBase<TParent>`、`ICommandContext`（含 `HasOption`、`UnmatchedTokens`、`Output`、`Services`、`Configuration`）、`ExitCodes`（`0/1/2/130`）、`CommandUsageException`；
     - `Output/`：`OutputFormat`（`Text`/`Json`）、`IOutputWriter`（显式隔离结果流与诊断流）；
     - `Plugins/`：`IDotrackPlugin`、`IPluginBuilder`（显式传入 `IConfiguration` 与 `IServiceCollection`）、`PluginMetadataAttribute`；
     - `Host/`：`IHostPaths`、`IHostMetadata`、`HostApiVersion`（当前 `0.1`）。
  4. 编写 `Dotrack.Abstractions.Tests`：通过反射检查 `Dotrack.Abstractions` 程序集的 `GetReferencedAssemblies()`，断言零引用 `System.CommandLine`、`NuGet.*` 及宿主内部程序集，且共享抽象依赖满足 `8.0.x` 基线。
  5. 检查入口：`dotnet build Dotrack.sln` 与 `dotnet test tests/Dotrack.Abstractions.Tests/Dotrack.Abstractions.Tests.csproj`（覆盖 `net8.0` 与 `net10.0` 双目标，0 Warning）。
  6. 风险：注意 `CentralPackageTransitivePinningEnabled=true` 下双目标传递依赖版本冲突，需在 `Directory.Packages.props` 显式统一锁定。

## Handoff and reception / 交接与接收

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A01-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#3`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#7` 与 `#8`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基线 `c0f28a9` + 当前工作区未提交的 `README.md`、`docs/architecture.md`、`docs/intent/`、`docs/plan/`、`docs/task/`；实施时勿改动他人/主责文档，仅更新本任务文档的接收与交付章节）
- 回报位置与渠道：更新本节接收记录及下方进展/交付章节，更新频道任务 `#3` 状态（开工置 `in_progress`），并通过 Conflua `message_publish` 向主责 `产品（0SHW8GKYR012H）` 回报
- 接收记录：2026-12-16 10:20 `开发（0SHWFCJ4W02S4）` 已接收任务 `T01`（频道 `#3`，分配编号 `A01-01`），核对工作区 `<workspace>/dotrack`（分支 `develop`，基线 `c0f28a9` + 未提交架构/计划文档）、已确认 `docs/architecture.md` 与 `AGENTS.md` 硬约束，已将频道任务 `#3` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成全部范围实现与双目标 Release/Debug 构建及单元测试，待主责审查 diff 后验收收口；无阻塞。
- 交付：
  - 工程基线：
    - `global.json`：`sdk.version` 由 `10.0.0` 修正为 `10.0.100`（保留 `rollForward: "latestFeature"`），本机 `.NET 10.0.405` SDK 正常加载。
    - `Directory.Build.props`：保持 `Nullable=enable`、`TreatWarningsAsErrors=true`、`EnforceCodeStyleInBuild=true`、`EnableNETAnalyzers=true`、`AnalysisLevel=latest`；区分测试项目（`IsTestProject=true`、`IsPackable=false`）与核心库项目，为非测试项目按条件注入 `InternalsVisibleTo`（支持 `IncludeInternalsVisibleTo=false` 豁免）。
    - `Directory.Packages.props`：中央包管理并开启 `CentralPackageTransitivePinningEnabled=true`，锁定 `Microsoft.Extensions.Configuration.Abstractions` (`8.0.0`)、`Microsoft.Extensions.DependencyInjection.Abstractions` (`8.0.2`)、`Microsoft.Extensions.Logging.Abstractions` (`8.0.3`)、`Microsoft.Extensions.Primitives` (`8.0.0`)、`System.CommandLine` (`2.0.16`)、`Microsoft.NET.Test.Sdk` (`18.13.0`)、`xunit` (`2.9.3`)、`xunit.runner.visualstudio` (`3.1.5`)。
    - `Dotrack.sln`：纳入全部 5 个核心项目（`src/` 解决方案文件夹）与 4 个测试项目（`tests/` 解决方案文件夹）。
  - 5 核心项目 + 4 测试项目双目标骨架（统一 `<TargetFrameworks>net8.0;net10.0</TargetFrameworks>`）：
    - `src/Dotrack.Abstractions/Dotrack.Abstractions.csproj`（开启 `GenerateDocumentationFile=true`，仅引用 3 个 `8.0.x` `Microsoft.Extensions.*.Abstractions` 包）
    - `src/Dotrack.Core/Dotrack.Core.csproj`（仅项目依赖 `Dotrack.Abstractions` + 包依赖 `System.CommandLine` `2.0.16`）
    - `src/Dotrack.Plugins/Dotrack.Plugins.csproj`（仅项目依赖 `Dotrack.Abstractions`）
    - `src/Dotrack.Sdk/Dotrack.Sdk.csproj`（无运行时污染打包骨架：`IncludeBuildOutput=false`、`IncludeInternalsVisibleTo=false`，传递依赖 `Dotrack.Abstractions`）
    - `src/Dotrack.Host/Dotrack.Host.csproj`（`OutputType=Exe`、`PackAsTool=true`、`ToolCommandName=dotrack`，依赖 `Dotrack.Core` + `Dotrack.Plugins`）与最小入口 `src/Dotrack.Host/Program.cs`（返回 `ExitCodes.Success` 以满足双目标 Exe 编译）
    - `tests/Dotrack.{Abstractions,Core,Plugins,Host}.Tests/*.csproj`
  - `Dotrack.Abstractions` 公共契约（18 个源码文件，零底层解析库与 `NuGet.*` 引用）：
    - `Commands/`：`CommandAttribute`、`OptionAttribute`（兼容 `"-k|--key"` 管道模板自动 `.Trim()`、大小写敏感及显式 `Name`/`Aliases`/`Description`/`Required`/`ValueName`/`Hidden` 与 `GetNames()`）、`ArgumentAttribute(int order, ...)`、`ParentCommandAttribute`、`ICommand`、`CommandBase`、`CommandBase<TParent>`、`ICommandContext`（含 `Format`、`Output`、`Services`、`Configuration`、`Host`、`Paths`、`IsVerbose`、`ActiveProfile`、`UnmatchedTokens`、`HasOption`、`TryGetOptionValue`、`TryGetArgumentValue`）、`ICommandBuilder`（支撑 `T02` 与 `IPluginBuilder` 流式编程式命令注册）、`ExitCodes`（`0/1/2/130`）、`CommandUsageException`
    - `Output/`：`OutputFormat`（`Text`/`Json`）、`IOutputWriter`（显式隔离 `stdout` 结果流与 `stderr` 诊断/警告/错误流）
    - `Plugins/`：`IDotrackPlugin`、`IPluginBuilder`（显式暴露 `IConfiguration`、`IServiceCollection`、`IHostMetadata`、`IHostPaths` 及声明式/程序集扫描/流式命令注册入口）、`PluginMetadataAttribute`
    - `Host/`：`IHostPaths`（5 目录属性）、`IHostMetadata`（应用名、命令名、环境变量前缀、版本、`HostApiVersion`）、`HostApiVersion`（当前 `0.1`、`Parse`/`TryParse`、`0.x` 严格匹配与 `1.0+` SemVer 兼容判定）
  - `Dotrack.Abstractions.Tests` 纯度锁与契约单测（4 个测试文件，单目标 57 个用例、双目标合计 114 个通过）：
    - `ContractPurityTests.cs`：反射断言 `Dotrack.Abstractions.dll` 引用程序集与全部公开签名零泄露 `System.CommandLine`、`NuGet.*`、`McMaster*` 及 `Dotrack.{Core,Plugins,Host,Sdk}`，且全部非 BCL 引用严格落在 5 白名单内并满足 `8.0.x` 下界
    - `ExitCodesAndExceptionTests.cs`、`HostApiVersionTests.cs`、`CommandContractsTests.cs`
- 版本和证据：工作区未提交改动（基于 `develop` / `c0f28a9`，未执行 `git commit`/`push`）；`src/Dotrack.Abstractions/bin/Release/{net8.0,net10.0}/Dotrack.Abstractions.deps.json` 实测仅含 `Microsoft.Extensions.{Configuration,DependencyInjection,Logging}.Abstractions` 与 `Microsoft.Extensions.Primitives`（均为 `8.0.x`）。
- 检查和验收：
  - `dotnet --version` → `10.0.405`
  - `dotnet build Dotrack.sln -c Release` → `Build succeeded. 0 Warning(s), 0 Error(s)`（9 项目 × `net8.0`/`net10.0` 全过）
  - `dotnet test Dotrack.sln -c Release` → 退出码 `0`；`Dotrack.Abstractions.Tests`：`net8.0` 57/57 Passed、`net10.0` 57/57 Passed（其余 3 个骨架测试项目 0 用例、0 失败）
  - `dotnet build Dotrack.sln` & `dotnet test Dotrack.sln --no-build`（Debug）→ `0 Warning(s), 0 Error(s)`，双目标 57/57 Passed
- 风险与未完成项：
  - `Dotrack.Host` 因 `OutputType=Exe` 包含最小 `Program.cs` 占位入口（将在 `T04` 替换为完整宿主启动链）；
  - `Dotrack.{Core,Plugins,Host}.Tests` 当前为空测试骨架，待 `T02`–`T04` 填充用例；
  - `T02` 需按架构风险项实测 `System.CommandLine` `2.0.16` 对多字母短别名（如 `-pv`）与 `AllowMultipleArgumentsPerToken = false` 的边界行为。
