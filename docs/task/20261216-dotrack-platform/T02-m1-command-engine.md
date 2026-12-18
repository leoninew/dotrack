# Task / 子任务 T02：m1-command-engine

最后修改时间: 2026-12-16 10:32:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T02`、方案修订 `r1`
- 交付与验收：完成 `Dotrack.Core` 命令引擎与 `System.CommandLine` 2.0 内部封装及全套单元测试；覆盖意图验收编号 `A03`
- 工作范围与直接依赖：
  - 可写范围：`src/Dotrack.Core/Commands/**`、`src/Dotrack.Core/Parsing/**`、`src/Dotrack.Core/Execution/**`、`src/Dotrack.Core/Output/**`、`tests/Dotrack.Core.Tests/Commands/**`、`tests/Dotrack.Core.Tests/Parsing/**`、`tests/Dotrack.Core.Tests/Execution/**`、`tests/Dotrack.Core.Tests/Output/**`
  - 直接依赖：`T01` 已审查接受（依赖 `Dotrack.Abstractions` 契约与 `Dotrack.Core.csproj` 骨架）
- 技术方案与检查：
  1. **命令扫描与注册模型**：支持声明式类（`CommandBase` / `CommandBase<TParent>` / `[ParentCommand]`，任意深度嵌套）与编程式流式命令定义；支持占位顶层命令节点注册（供 M2 索引懒加载 Stage 1 复用）。
  2. **参数与选项绑定**：
     - 位置参数强制检查显式 `Order`（禁止重复或负数；多值尾参 `T[]` / `IReadOnlyList<T>` 仅允许在最大 `Order` 末尾）；
     - 强类型转换矩阵：`string`、`bool`、`int`/`long`/`double`/`decimal`、`enum`、`Guid`、`TimeSpan`、`DateTimeOffset`、`Uri`、`FileInfo`/`DirectoryInfo`、集合与可空类型、默认值与必填；
     - 选项模板兼容 `"-k|--key"`（自动 `.Trim()`），大小写敏感（`-O` 与 `-o` 互不冲突），支持多字母单横杠短别名（如 `-pv`/`-fv`/`-sv`）；多值选项显式设置 `AllowMultipleArgumentsPerToken = false` 防止误吞位置尾参；
     - 注册期检测同层重名命令、命令别名冲突、同命令内选项别名冲突（`StringComparer.Ordinal`）。
  3. **全局选项防冲突与局部遮蔽**：宿主全局选项 `--output` / `--output-format`、`--profile`、`--verbose`、`--no-plugin` 不占单字母短选项；若子命令自行声明 `--output` 则允许局部优先遮蔽，同时保留 `--output-format` 与 `DOTRACK_OUTPUT` 控制输出格式。
  4. **`System.CommandLine` 2.0 封装与执行规范**：
     - 全部 `System.CommandLine` 类型严格设为 `internal`；
     - 关闭 `EnableDefaultExceptionHandler`，将解析错误、类型转换失败、`DataAnnotations` 与 `IValidatableObject` 校验失败精确归因到命令/参数名并统一返回退出码 **`2`**，取消中断返回 **`130`**，未捕获异常返回 **`1`**；
     - 无自身执行体的父命令自动渲染帮助并返回 `0`；
     - `InvocationConfiguration.Output`/`Error` 注入可测试 `TextWriter`，实现 `TextOutputWriter` 与 `JsonOutputWriter`，严格保证 `stdout` 仅输出业务结果、诊断日志全走 `stderr`。
  5. 检查入口：`dotnet test tests/Dotrack.Core.Tests/Dotrack.Core.Tests.csproj`（双目标 `net8.0` & `net10.0`，须覆盖全部 `devcloud-cli` 能力对等边界用例）。
  6. 风险：需重点核验 `System.CommandLine` 2.0 对多字母短别名（`-pv`）与 `AllowMultipleArgumentsPerToken = false` 的实际行为，并用单测固化。

## Handoff and reception / 交接与接收

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A02-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#5`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#7` 与 `#8`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基于已验收 `T01` 工作区快照；勿改主责既有文档，仅更新本任务文档接收与交付章节）
- 回报位置与渠道：开工前将频道任务 `#5` 置 `in_progress` 并更新本节接收记录，完成后更新下方进展/交付章节并通过 Conflua `message_publish` 回报 `@产品`
- 接收记录：2026-12-16 10:27 `开发（0SHWFCJ4W02S4）` 已接收任务 `T02`（频道 `#5`，分配编号 `A02-01`），基于已验收 `T01` 工作区快照核对 `docs/architecture.md` 第 3 节与验收红线，已将频道任务 `#5` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成全部命令引擎实现、`System.CommandLine` 2.0.16 内部适配与双目标全量单测，待主责审查 diff 后验收；无阻塞。
- 交付：
  - `Directory.Packages.props` & `tests/Dotrack.Core.Tests/Dotrack.Core.Tests.csproj`：增补测试用 DI/配置实现包 `Microsoft.Extensions.Configuration` (`8.0.0`) 与 `Microsoft.Extensions.DependencyInjection` (`8.0.1`)；`Dotrack.Core` 仍仅依赖 `Dotrack.Abstractions` + `System.CommandLine` (`2.0.16`)。
  - `src/Dotrack.Core/Output/`（3 文件）：`TextOutputWriter.cs`、`JsonOutputWriter.cs`、`OutputWriterFactory.cs`（严格区分 `stdout` 业务结果与 `stderr` 诊断/警告/错误流）。
  - `src/Dotrack.Core/Parsing/`（4 文件）：`GlobalOptionNames.cs`（宿主全局选项不占单字母短别名）、`Stage0ParseResult.cs`、`Stage0ArgumentParser.cs`（支持 `--no-plugin`/`--profile`/`--output`/`--output-format`/`--verbose`、环境变量注入、自定义白标前缀、`--` 终止符及子命令局部 `--output <file>` 防误判）、`ValueConverter.cs`（全矩阵强类型标量与集合转换，枚举忽略大小写并拒绝未定义值）。
  - `src/Dotrack.Core/Commands/`（6 文件）：`CommandRegistrationException.cs`、`OptionDescriptor.cs`、`ArgumentDescriptor.cs`、`CommandDescriptor.cs`、`CommandBuilder.cs`、`CommandRegistry.cs`（支持 `CommandBase` / `CommandBase<TParent>` / `[ParentCommand]` 任意深度嵌套、编程式 `ICommandBuilder`、Stage 1 占位顶层命令注册/移除、同层重名与命令别名冲突检测、同命令内严格大小写敏感 `StringComparer.Ordinal` 选项冲突检测、位置参数显式 `Order` 及尾参集合位置校验、父级循环与缺失检测）。
  - `src/Dotrack.Core/Execution/`（4 文件）：`CommandContext.cs`、`CommandInvocationOptions.cs`、`SystemCommandLineAdapter.cs`（`internal` 封装全部 `System.CommandLine` 2.0 类型；移除默认 `VersionOption`；使用自定义 `GroupHelpAction` 保持 `ClearsParseErrors=false` 使分组父命令默认输出帮助且非法选项仍返回 `2`；多值选项强制 `AllowMultipleArgumentsPerToken=false` + `Arity=OneOrMore` 防吞尾参）、`CommandEngine.cs`（关闭 `EnableDefaultExceptionHandler`；从外部既有单次构建的 `IServiceProvider` 激活命令；执行前跑 `Validator.TryValidateObject(..., validateAllProperties: true)` 覆盖 `DataAnnotations` + `IValidatableObject` 并精确归因至命令路径与 CLI 选项/参数名；严格映射 `0`/`1`/`2`/`130` 退出码）。
  - `tests/Dotrack.Core.Tests/`（5 文件，单目标 40 用例、双目标 80/80 通过）：`TestFixtures.cs`、`Commands/CommandRegistryTests.cs`（含反射断言 `Dotrack.Core` 公开 API 零泄露 `System.CommandLine.*`）、`Parsing/Stage0ArgumentParserTests.cs`、`Output/OutputWriterTests.cs`、`Execution/CommandEngineTests.cs`（全覆盖强类型矩阵、`-pv`/`-fv`/`-sv` + `-rq`、`-o`/`-O`/`-u`/`-U`、`-H` 防吞尾参、`--output` 局部遮蔽与 `--output-format`/`DOTRACK_OUTPUT`、分组父命令默认帮助与非法选项退出码 `2`、`DataAnnotations` + `IValidatableObject` 归因、`0`/`1`/`2`/`130`、JSON 输出纯净度与单容器 DI 注入）。
- 版本和证据：工作区未提交改动（基于已验收 `T01` 快照，未触碰 `Dotrack.Abstractions` 与主责文档，未执行 `git commit`/`push`）。
- 检查和验收：
  - `dotnet build Dotrack.sln -c Release` → `Build succeeded. 0 Warning(s), 0 Error(s)`（9 项目 × `net8.0`/`net10.0`）
  - `dotnet test Dotrack.sln -c Release --no-build` → 退出码 `0`：
    - `Dotrack.Abstractions.Tests`：`net8.0` 57/57 Passed、`net10.0` 57/57 Passed
    - `Dotrack.Core.Tests`：`net8.0` 40/40 Passed、`net10.0` 40/40 Passed
- 风险与未完成项：
  - 已通过实测固化 `System.CommandLine` 2.0.16 关键边界：多字母短别名 `-pv`/`-fv`/`-sv` 与 POSIX 组合 `-rq` 共存正常；`AllowMultipleArgumentsPerToken=false` + `Arity=OneOrMore` 有效防止 `-H` 误吞位置尾参；`GroupHelpAction` 避免 `HelpAction.ClearsParseErrors=true` 吞掉分组父命令上的非法选项错误。
  - `T03` 可直接复用 `Stage0ArgumentParser`、`CommandEngine`、`CommandInvocationOptions.VersionHandler` 与 `OutputWriterFactory` 组装 `DotrackHostBuilder` 及内置 `version`/`config` 命令。
