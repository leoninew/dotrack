# Task / 子任务 T10：m3-doctor-diagnostics

最后修改时间: 2026-12-16 10:22:00

## Review status / 审查状态

Draft

## Parent and scope / 父任务与范围

- 总意图与权威总计划：`docs/intent/20261216-dotrack-platform.md`、`docs/plan/20261216-dotrack-platform.md`、任务 `T10`、方案修订 `r1`
- 交付与验收：实现 `dotrack doctor` 全链路诊断命令（支持 `--output text|json`）及异常检出 E2E 测试，收口 M3；覆盖意图验收编号 `A11`
- 工作范围与直接依赖：
  - 可写范围：`src/DotRack.Plugins/Diagnostics/**`、`src/DotRack.Plugins/Commands/Doctor*`、`src/DotRack.Host/**`、`tests/DotRack.Host.Tests/Doctor/**`
  - 直接依赖：`T09` 已审查接受（依赖完整源管理、凭据体系与插件生命周期）
- 技术方案与检查：
  1. 实现模块化诊断检查器集合（`IDoctorCheck`），执行过程**不加载任何业务插件 ALC**：
     - 环境与路径：`DOTRACK_HOME`、目录可读写性、POSIX 凭据文件权限 `0600` 核查；
     - 配置有效性：`config.json` 与当前 Profile JSON 语法及 schema 检查；
     - 源连通性：已启用 NuGet 源（可配置超时及 `--skip-network` 离线开关）可达性与认证状态检测；
     - 插件完整性：`plugins.json` 记录与磁盘目录存在性、Manifest 解析、`hostApiVersion` 兼容性、SHA-256 载荷篡改校验；
     - 索引一致性：`command-index.json` 与已启用插件 Manifest 摘要一致性及命令冲突检查；
     - 状态汇总：明确列出 `degraded` 插件及修复建议（如重新安装或卸载）。
  2. 退出码约定：全部通过或仅告警返回 `0`（或配合 `--strict` 将告警升为失败），存在严重故障项返回 `1`；支持 `--output text|json`。
  3. 检查入口：`dotnet build DotRack.sln -c Release` 与 `dotnet test DotRack.sln -c Release`（双目标全绿，含构造配置损坏/载荷篡改/索引漂移/源不可达的 E2E 检出测试），并更新 `docs/verification/20261216-dotrack-platform.md` 的 M3 验证记录。
  4. 风险：网络源探活须有严格短超时与 `CancellationToken` 支持，避免内网断网时 `doctor` 长时间卡顿。

## Handoff and reception / 交接与接收

- 分配与授权：待 M3 授权且 `T09` 验收后登记
- 工作区、基线和前置版本：`<workspace>/dotrack`（待填 `T09` 交付版本）
- 回报位置与渠道：更新本节下方进度与交付记录，并在频道 `0SHW8F4Q402JV` 同步频道任务状态与 M3 整体验收汇报
- 接收记录：待分配后填写

## Progress and submission / 进展与交付

- 进展与阻塞：待启动
- 交付：待交付
- 版本和证据：待补充
- 检查和验收：待运行
- 风险与未完成项：无
