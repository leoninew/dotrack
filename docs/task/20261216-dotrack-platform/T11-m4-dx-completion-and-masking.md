# Task / 子任务 T11：m4-dx-completion-and-masking

最后修改时间: 2026-12-16 13:29:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T11`、方案修订 `r1`
- 交付与验收：实现 Shell 自动补全（PowerShell/Bash/Zsh）、插件脚手架、配置敏感项脱敏（低优先级增强）以及 `samples/MinimalPlugin` 与 `samples/WhiteLabelHost` 可运行示例；覆盖意图验收编号 `A12`
- 工作范围与直接依赖：
  - 可写范围：`src/Dotrack.Core/Completion/**`、`src/Dotrack.Core/Configuration/**`、`src/Dotrack.Core/Execution/**`、`src/Dotrack.Core/Hosting/**`、`src/Dotrack.Plugins/Registry/ReservedHostCommands.cs`、`src/Dotrack.Plugins/Scaffolding/**`、`src/Dotrack.Plugins/Commands/PluginInitCommand.cs`、`src/Dotrack.Host/DotrackApplication.cs`、`samples/**`、`tests/Dotrack.Core.Tests/**`、`tests/Dotrack.Plugins.Tests/**`、`tests/Dotrack.Host.Tests/**`
  - 直接依赖：`T10` 已审查接受且 M3 整体验收通过（已提交至本地 `develop`：`376e347` / `4217080`）
- 技术方案与检查：
  1. **Shell 自动补全**：基于 `System.CommandLine` 2.0 `GetCompletions()` 与命令索引缓存实现动态补全入口，提供 `dotrack completion <powershell|bash|zsh>` 生成标准补全安装脚本（支持对内置命令与已安装插件顶层命令无加载秒级补全）。
  2. **插件脚手架**：提供 `dotrack plugin init`（或配套 `dotnet new` 模板包），一键生成支持 `net8.0;net10.0` 且接入 `Dotrack.Sdk` 的可打包插件工程。
  3. **配置敏感项脱敏（M4 低优先级增强）**：在 `config get/list` 中对命中敏感关键词（`token`/`password`/`secret`/`apikey`/`connectionstring`）的键默认输出掩码，提供显式 `--reveal` 明文查看开关。
  4. **最小示例（`samples/`）**：编写 `samples/MinimalPlugin`（演示声明式命令、强类型参数、DI/配置注入与 `Dotrack.Sdk` 自动打包）与 `samples/WhiteLabelHost`（演示仅引用 `Dotrack.Core` + `Dotrack.Plugins` 约 10 行构建自定义品牌 CLI）。
  5. 检查入口：`dotnet build Dotrack.sln`、`dotnet test Dotrack.sln`，并验证 `samples/` 工程在双目标下独立编译、打包与运行通过。
  6. 风险：注意 `samples/` 示例不随主发行包打包发布，需在 CI 验证其与最新版本包契约同步不腐化。

## Handoff and reception / 交接与接收

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A11-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#15`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#37`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基线提交 `4217080`；勿执行 `git commit`/`push`，勿改 `Dotrack.Abstractions` 及主责既有文档，仅更新本任务文档接收与交付章节）
- 回报位置与渠道：开工前将频道任务 `#15` 置 `in_progress` 并更新本节接收记录，完成后更新下方进展/交付章节并通过 Conflua `message_publish` 回报 `@产品`
- 接收记录：2026-12-16 13:16 `开发（0SHWFCJ4W02S4）` 已接收任务 `T11`（频道 `#15`，分配编号 `A11-01`），基于 M3 提交基线 `4217080` 核对 Shell 自动补全（零 `System.CommandLine` 泄露 + 零 ALC 加载）、`plugin init` 双目标脚手架、`config get/list` 敏感配置掩码与 `--reveal`、`samples/MinimalPlugin` 与 `samples/WhiteLabelHost` 及双目标验证要求，已将频道任务 `#15` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成（无阻塞，工作区保持未提交状态供主责审查真实 diff）
- 交付：
  - **Shell 自动补全（PowerShell / Bash / Zsh，零 `System.CommandLine` 泄露、零插件 ALC 加载）**：
    - `src/Dotrack.Plugins/Registry/ReservedHostCommands.cs`：将 `completion` 与 `__complete` 纳入宿主保留命令（确保 Stage 1 占位索引即停、零 ALC 加载）
    - `src/Dotrack.Core/Completion/`：`CompletionShell.cs`、`CompletionSuggestion.cs`、`CompletionEngine.cs`（封装 `System.CommandLine` 2.0 `ParseResult.GetCompletions()` 且支持短别名如 `gr` 展开至兄弟命令 `greet`）、`CompletionScriptGenerator.cs`（按 `context.Host.CommandName` 白标参数化生成 PowerShell/Bash/Zsh 补全脚本）
    - `src/Dotrack.Core/Execution/SystemCommandLineAdapter.cs`：为 `--output`/`--output-format` 补充 `text`/`json` 候选，并为所有枚举参数/选项自动注册小写枚举补全候选
    - `src/Dotrack.Core/Hosting/Commands/`：`CompletionCommand.cs`（`completion <powershell|bash|zsh>`，`--output text|json`）、`CompletionSuggestCommand.cs`（隐藏 `completion suggest --line --position`）、`HiddenCompleteCommand.cs`（隐藏顶层 `__complete`）并在 `DotrackHostBuilder.cs` 注册
  - **插件脚手架（`dotrack plugin init`）**：
    - `src/Dotrack.Plugins/Scaffolding/PluginScaffolder.cs`、`src/Dotrack.Plugins/Commands/PluginInitCommand.cs`：支持 `--dir|--output-dir`、`--command`、`--sdk-version`、`--force`、`--output text|json`，校验标识符与保留命令，一键生成可双目标（`net8.0;net10.0`）编译打包的 `<Name>.csproj`、`<Prefix>Plugin.cs`、`<Prefix>Command.cs`、`README.md`（Bash 语法、正斜线路径）
    - `src/Dotrack.Host/DotrackApplication.cs`：无条件注册 `PluginScaffolder` 与 `PluginInitCommand`（`--no-plugin` 下可用）
  - **配置敏感项脱敏（M4 低优先级增强）**：
    - `src/Dotrack.Core/Configuration/SensitiveConfigMasker.cs`：固定掩码 `********`（不泄露长度），识别 `token`/`password`/`passwd`/`secret`/`apikey`/`api_key`/`api-key`/`connectionstring`/`connection_string`/`connection-string`/`privatekey`/`private_key`/`private-key`/`credential` 及独立词段 `pat`（不误伤 `path`/`filePath`/`compat`/`pattern`/`patch`）
    - `src/Dotrack.Core/Hosting/Commands/ConfigGetCommand.cs`、`ConfigListCommand.cs`：默认脱敏（覆盖 `text`/`table`/`env`/`json`，JSON 附 `masked: true/false`），提供 `--reveal` 明文开关
  - **双目标可运行示例（`samples/`，不入 `Dotrack.sln` 或主发行包）**：
    - `samples/MinimalPlugin/`：`MinimalPlugin.csproj`、`MinimalPluginEntry.cs`、`GreetCommand.cs`、`README.md`
    - `samples/WhiteLabelHost/`：`WhiteLabelHost.csproj`、`Program.cs`（`AcmeCli` / `acme` / `ACME_` 白标宿主）、`README.md`
  - **双目标测试与测试基建优化**：
    - `tests/Dotrack.Core.Tests/CompletionAndMaskingTests.cs`、`DotrackHostBuilderAndBuiltInCommandsTests.cs`（适配 `auth:token` 默认掩码并同时验证 `--reveal`）
    - `tests/Dotrack.Plugins.Tests/Scaffolding/PluginInitAndCompletionZeroAlcTests.cs`（覆盖 `plugin init` 真实 `dotnet pack` + 安装运行与零 ALC 补全断言）、`Sdk/DotrackSdkPackagingTests.cs`（同进程共享一次 `Dotrack.Sdk` 本地包构建消除多类并行锁争用）
    - `tests/Dotrack.Host.Tests/Samples/SamplesAndDxE2ETests.cs`（在隔离临时目录打包 `MinimalPlugin`、构建 `WhiteLabelHost` 并执行双目标真实子进程 E2E）
- 版本和证据：
  - 基于 M3 提交 `4217080`（工作区未提交，供主责审查真实 diff）
- 检查和验收：
  - `dotnet build Dotrack.sln -c Release`：通过，**0 Warning(s) / 0 Error(s)**（全 9 项目 × `net8.0`/`net10.0`）
  - `dotnet test Dotrack.sln -c Release --no-build`：全绿 **430/430**（0 Failed / 0 Skipped）：
    - `Dotrack.Abstractions.Tests`：`net8.0` 57/57、`net10.0` 57/57
    - `Dotrack.Core.Tests`：`net8.0` 85/85、`net10.0` 85/85（含 `DotrackCorePublicApi_MustNotLeakSystemCommandLineTypes` 零泄露断言与新增补全/脱敏单测）
    - `Dotrack.Plugins.Tests`：`net8.0` 57/57、`net10.0` 57/57（含 `PluginRuntimeBoundaryTests`、`plugin init` 真打包运行与零 ALC 补全断言）
    - `Dotrack.Host.Tests`：`net8.0` 16/16、`net10.0` 16/16（含 `SamplesAndDxE2ETests` 双目标 `MinimalPlugin` + `WhiteLabelHost` 端到端闭环）
  - `dotnet pack Dotrack.sln -c Release --no-build -o <temp>`：通过（退出码 `0`，仅产出 5 个主包 `Dotrack.{Abstractions,Core,Host,Plugins,Sdk}.0.1.0.nupkg`，无 `samples` 或 `TestPlugins` 混入，临时目录已清理）
  - 残留目录检查：`samples/` `bin`/`obj` = `0`，`tests/TestPlugins/` `bin`/`obj` = `0`
- 风险与未完成项：无。
