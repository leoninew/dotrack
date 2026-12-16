# Task / 子任务 T11：m4-dx-completion-and-masking

最后修改时间: 2026-12-16 10:22:00

## Review status / 审查状态

Draft

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T11`、方案修订 `r1`
- 交付与验收：实现 Shell 自动补全（PowerShell/Bash/Zsh）、插件脚手架、配置敏感项脱敏（低优先级增强）以及 `samples/MinimalPlugin` 与 `samples/WhiteLabelHost` 可运行示例；覆盖意图验收编号 `A12`
- 工作范围与直接依赖：
  - 可写范围：`src/DotRack.Core/Completion/**`、`src/DotRack.Core/Configuration/**`、`src/DotRack.Plugins/Scaffolding/**`、`samples/**`、`tests/DotRack.Core.Tests/Completion/**`、`tests/DotRack.Host.Tests/**`
  - 直接依赖：`T10` 已审查接受且 M3 整体验收通过
- 技术方案与检查：
  1. **Shell 自动补全**：基于 `System.CommandLine` 2.0 `GetCompletions()` 与命令索引缓存实现动态补全入口，提供 `dotrack completion <powershell|bash|zsh>` 生成标准补全安装脚本（支持对内置命令与已安装插件顶层命令无加载秒级补全）。
  2. **插件脚手架**：提供 `dotrack plugin init`（或配套 `dotnet new` 模板包），一键生成支持 `net8.0;net10.0` 且接入 `DotRack.Sdk` 的可打包插件工程。
  3. **配置敏感项脱敏（M4 低优先级增强）**：在 `config get/list` 中对命中敏感关键词（`token`/`password`/`secret`/`apikey`/`connectionstring`）的键默认输出掩码，提供显式 `--reveal` 明文查看开关。
  4. **最小示例（`samples/`）**：编写 `samples/MinimalPlugin`（演示声明式命令、强类型参数、DI/配置注入与 `DotRack.Sdk` 自动打包）与 `samples/WhiteLabelHost`（演示仅引用 `DotRack.Core` + `DotRack.Plugins` 约 10 行构建自定义品牌 CLI）。
  5. 检查入口：`dotnet build DotRack.sln`、`dotnet test DotRack.sln`，并验证 `samples/` 工程在双目标下独立编译、打包与运行通过。
  6. 风险：注意 `samples/` 示例不随主发行包打包发布，需在 CI 验证其与最新版本包契约同步不腐化。

## Handoff and reception / 交接与接收

- 分配与授权：待 M3 验收完成并获 M4 授权后登记
- 工作区、基线和前置版本：`<workspace>/dotrack`（待填 M3 交付版本）
- 回报位置与渠道：更新本节下方进度与交付记录，并在频道 `0SHW8F4Q402JV` 同步频道任务状态
- 接收记录：待分配后填写

## Progress and submission / 进展与交付

- 进展与阻塞：待启动
- 交付：待交付
- 版本和证据：待补充
- 检查和验收：待运行
- 风险与未完成项：无
