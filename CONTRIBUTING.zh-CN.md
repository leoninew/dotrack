[English](CONTRIBUTING.md) | 简体中文

# 参与 Dotrack 贡献

感谢你对 **Dotrack** 的关注与贡献！

## 开发环境要求

- [.NET 10 SDK](https://dotnet.microsoft.com/download)（参见 `global.json`）——项目双目标构建 `net8.0` 与 `net10.0`（CI 同时安装 .NET 8 与 .NET 10 LTS SDK）。
- Git 与 Bash（Windows 下可使用 Git Bash）用于执行构建与验证脚本。

## 仓库规范

开始改动前请先阅读：
- [AGENTS.zh-CN.md](AGENTS.zh-CN.md) — 架构硬约束与工程规范。
- [docs/architecture.zh-CN.md](docs/architecture.zh-CN.md) — 平台架构与 5 包边界。
- [docs/plugin-development.zh-CN.md](docs/plugin-development.zh-CN.md) — 插件契约与开发指南。

核心红线：
- `Dotrack.Abstractions` 禁止泄露底层命令行解析器类型，也不混入无关通用工具类。
- 禁止调用 `dotnet` 子进程或虚拟 `.csproj` 管理插件，统一使用原生 `NuGet.Protocol`。
- 禁止在插件注册阶段提前调用 `BuildServiceProvider()`。
- 严格遵守 `stdout` 业务输出（`--output text|json`）与 `stderr` 日志/诊断分离。
- 双目标（`net8.0` / `net10.0`）保持 `Nullable=enable` 与 `TreatWarningsAsErrors=true` 零警告。

## 提交流程

1. Fork 本仓库并基于默认开发分支 **`develop`** 拉出特性/修复分支。
2. 编写聚焦的改动，并补齐单元测试或 E2E 测试。
3. 提交 Pull Request 前请在本地运行全量验证：
   ```bash
   dotnet build Dotrack.sln -c Release
   dotnet test Dotrack.sln -c Release --no-build
   bash scripts/verify-e2e.sh
   ```
4. 涉及命令或行为变更时，请同步更新中英双语文档。
5. 向 `develop` 分支发起 Pull Request 并按模板填写说明。

## 提交信息规范

遵循 Conventional Commits（如 `feat(core): ...`、`fix(plugins): ...`、`docs(usage): ...`）。

## 行为准则

本项目遵守 [Contributor Covenant 行为准则](CODE_OF_CONDUCT.md)。
