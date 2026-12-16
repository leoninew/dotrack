# Task / 子任务 T03：m1-config-and-builtin-commands

最后修改时间: 2026-12-16 10:42:00

## Review status / 审查状态

Accepted

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T03`、方案修订 `r1`
- 交付与验收：完成 `DotRack.Core` 路径抽象（`IHostPaths`）、5 层多 Profile 分层配置、`DotRackHostBuilder`（白标复用基座）以及内置 `version` / `config` 全套命令与单元测试；覆盖意图验收编号 `A04`
- 工作范围与直接依赖：
  - 可写范围：`src/DotRack.Core/Configuration/**`、`src/DotRack.Core/Hosting/**`、`tests/DotRack.Core.Tests/Configuration/**`、`tests/DotRack.Core.Tests/Hosting/**`
  - 直接依赖：`T02` 已审查接受（依赖 `DotRack.Core` 命令引擎、输出抽象与执行管线）
- 技术方案与检查：
  1. **`IHostPaths` 与路径解析**：支持注入自定义环境变量与 OS 平台检测；设置 `DOTRACK_HOME`（或白标自定义 `<PREFIX>_HOME`）时将 `ConfigDirectory`/`DataDirectory`/`CacheDirectory` 收敛于其下；未设置时按平台目录规范解析（Windows `%LOCALAPPDATA%/dotrack`、macOS `Application Support` & `Caches`、Linux XDG 规范），禁止调用 `Assembly.GetEntryAssembly()`。
  2. **5 层分层配置与来源追踪**：实现 `Defaults` → `Base Config (config.json)` → `Active Profile (profiles/<name>.json)` → `Env (<PREFIX>_*，__ 映射层级)` → `CLI 全局选项` 合并引擎，并为每个配置键记录生效来源（`Default`/`BaseConfig`/`Profile:<name>`/`Environment`/`CommandLine`）供 `--show-source` 展示；Profile 优先级为 `--profile` > `DOTRACK_PROFILE` > `config.json` `activeProfile` > `"default"`。
  3. **可复用 `DotRackHostBuilder`**：提供给 `DotRack.Host` 与外部白标宿主使用，统一编排 Stage 0 早解析、分层配置、DI 容器构建（严格单次构建，禁止提前 `BuildServiceProvider()`）、stderr 日志管线与插件扩展点挂载。
  4. **内置命令**：
     - `version`（及 `--version`）：输出宿主版本、运行时框架（`net8.0`/`net10.0`）、`hostApiVersion`、OS/Arch，支持 `--output text|json`；
     - `config get <key>`、`config set <key> <value>`（兼容 `k=v` 批量写入）、`config unset <key>`、`config list`（支持 `--show-source`、`--output text|json`、`--format env`）、`config reset`、`config path`（展示全部解析路径与来源），全套支持 `--profile`。
  5. 检查入口：`dotnet test tests/DotRack.Core.Tests/DotRack.Core.Tests.csproj`（双目标 `net8.0` & `net10.0`），测试全部在临时隔离目录通过注入 `DOTRACK_HOME` 执行，零污染本机用户目录。
  6. 风险：注意配置文件写入的原子性（写临时文件后替换）与并发/空 JSON 容错。

## Handoff and reception / 交接与接收

- 分配与授权：权威总计划 `docs/plan/20261216-dotrack-platform.md`（修订 `r1`）、分配编号 `A03-01`、执行者 `开发（0SHWFCJ4W02S4）`、频道任务 `#7`、授权依据 `channelId:0SHW8F4Q402JV` 消息 `#7` 与 `#8`
- 工作区、基线和前置版本：`<workspace>/dotrack`（分支 `develop`，基于已验收 `T02` 工作区快照，含主责对 `Stage0ArgumentParser` / `CommandEngine` 的 2 处边界修平；勿改 `DotRack.Abstractions` 与主责既有文档，仅更新本任务文档接收与交付章节）
- 回报位置与渠道：开工前将频道任务 `#7` 置 `in_progress` 并更新本节接收记录，完成后更新下方进展/交付章节并通过 Conflua `message_publish` 回报 `@产品`
- 接收记录：2026-12-16 10:40 `开发（0SHWFCJ4W02S4）` 已接收任务 `T03`（频道 `#7`，分配编号 `A03-01`），基于已验收 `T02` 快照核对 `docs/architecture.md` 第 7 节与 `T04` 衔接需求，已将频道任务 `#7` 置为 `in_progress` 并开工。

## Progress and submission / 进展与交付

- 进展与阻塞：已完成路径抽象、5 层多 Profile 分层配置、原子 JSON 存储、`DotRackHostBuilder`、`StderrLoggerProvider`、插件启动钩子与内置 `version`/`config` 全套命令实现及隔离单测，待主责审查 diff 后验收；无阻塞。
- 交付：
  - 依赖登记：`Directory.Packages.props`（增补 `Microsoft.Extensions.Logging` `8.0.1`、`Microsoft.Extensions.Options` `8.0.2`）与 `src/DotRack.Core/DotRack.Core.csproj`（引用 `Microsoft.Extensions.{Configuration,DependencyInjection,Logging}` `8.0.x`）。
  - `src/DotRack.Core/Configuration/`（11 文件）：
    - 跨平台路径：`HostPlatform.cs`、`ResolvedHostPaths.cs`、`HostPathsResolver.cs`（零 `Assembly.GetEntryAssembly()` 耦合，支持显式目录、`<PREFIX>_HOME` 收敛、Windows `%LOCALAPPDATA%`/`%USERPROFILE%`、macOS `Application Support`/`Caches`、Linux XDG 规范与自定义白标目录名，并记录每项路径生效来源）。
    - 5 层配置与原子写入：`ConfigurationFileException.cs`、`ConfigKeyNormalizer.cs`、`JsonConfigFileStore.cs`（嵌套 JSON 读写、同目录 `.tmp` + `File.Move(..., overwrite: true)` 原子替换、空/损坏/非对象 JSON 明确诊断报错）、`ConfigEntry.cs`、`LayeredConfigurationSnapshot.cs`、`LayeredConfigurationLoader.cs`（严格 `Default` < `BaseConfig` < `Profile:<name>` < `Environment:<VAR>` < `CommandLine` 合并及每键溯源；Profile 优先级 `--profile` > `<PREFIX>PROFILE` > `config.json activeProfile` > `"default"`）、`IConfigManager.cs`、`ConfigManager.cs`。
  - `src/DotRack.Core/Hosting/`（12 文件）：
    - 宿主基座：`HostMetadata.cs`、`StderrLoggerProvider.cs`（`ILogger<T>` 全量写入注入 `StandardError`，`--verbose` 控制 `Debug` / `Warning` 级别，保障 `stdout` 零日志污染）、`IPluginBootstrapHook.cs`（含 `PluginBootstrapContext`，当 Stage 0 识别 `--no-plugin` 或 `<PREFIX>NO_PLUGIN=1|true` 时彻底跳过）、`DotRackHostBuilder.cs`（可复用白标宿主引导器，严格单次 `BuildServiceProvider()`）。
    - 内置命令 `Hosting/Commands/`：`VersionCommand.cs`（与根 `--version` 共用输出逻辑，含 `text`/`json` 与双目标 TFM 识别）、`ConfigCommand.cs`（分组父命令自动渲染帮助）、`ConfigGetCommand.cs`、`ConfigSetCommand.cs`（兼容 `k v` 与批量 `k=v` 及 `__` 归一化、`--base`）、`ConfigUnsetCommand.cs`、`ConfigListCommand.cs`（支持 `--show-source`、`--output json`、`--format env`）、`ConfigResetCommand.cs`（支持 `--yes`/`--base`）、`ConfigPathCommand.cs`。
  - `tests/DotRack.Core.Tests/` 新增 3 个完全隔离测试文件（临时目录 + 注入环境委托，零污染本机环境）：
    - `Configuration/HostPathsResolverTests.cs`
    - `Configuration/LayeredConfigurationTests.cs`
    - `Hosting/DotRackHostBuilderAndBuiltInCommandsTests.cs`
- 版本和证据：工作区未提交改动（基于已验收 `T02` 快照，未改动 `DotRack.Abstractions` 及主责文档，未执行 `git commit`/`push`；源码检索 `GetEntryAssembly` 为 0 命中）。
- 检查和验收：
  - `dotnet build DotRack.sln -c Release` → `Build succeeded. 0 Warning(s), 0 Error(s)`（9 项目 × `net8.0`/`net10.0`）
  - `dotnet test DotRack.sln -c Release --no-build` → 退出码 `0`：
    - `DotRack.Abstractions.Tests`：`net8.0` 57/57 Passed、`net10.0` 57/57 Passed
    - `DotRack.Core.Tests`：`net8.0` 60/60 Passed、`net10.0` 60/60 Passed（含 `DotRack.Core` 公开 API 零泄露 `System.CommandLine` 反射断言）
- 风险与未完成项：
  - `config.json` 损坏时启动配置加载将按预期明确报 `ConfigurationFileException` 并返回退出码 `1`；若后续需要允许 `config reset --base` 在 `config.json` 已损坏时绕过启动配置读取直接修复，可在 `T04` 或后续按需追加特例。
  - `T04` 可直接通过 `DotRackHostBuilder.AddPluginBootstrapHook(...)` 挂载 `DotRack.Plugins` 占位扩展点并复用 `--no-plugin` 零触发探针。
