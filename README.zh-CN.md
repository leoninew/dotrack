[English](README.md) | 简体中文

# Dotrack

基于 .NET（`net8.0` / `net10.0`）的模块化、插件化 CLI 平台底座。

Dotrack 提供自包含单文件命令行宿主（`dotrack`）、声明式插件开发 SDK、基于 NuGet 源与随包内置双通道的插件隔离加载运行时（`AssemblyLoadContext`）、多 Profile 分层配置、跨平台密钥托管、Shell 自动补全与 `doctor` 诊断。本仓库仅承载平台底座与最小示例，不包含具体业务插件。

## 安装

无需预装 `.NET SDK`，直接安装自包含单文件 `dotrack`（默认校验 GitHub Release `checksums.txt` SHA-256）：

**Linux / macOS：**

```bash
curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | sh
dotrack plugin install <plugin-id>
```

**Windows（PowerShell）：**

```powershell
irm https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.ps1 | iex
dotrack plugin install <plugin-id>
```

可在安装时通过 `--with <pluginId>`（Windows 管道模式设 `$env:DOTRACK_WITH = '<pluginId>'`）顺带安装插件。已有 .NET 8/10 SDK 的开发者也可用全局工具安装：

```bash
dotnet tool install -g Dotrack.Host
```

## 内置命令

所有内置命令均支持 `--output text|json`、`--profile <name>` 与 `--no-plugin`（排障保护模式）：

| 命令 | 用途 |
| --- | --- |
| `dotrack version` | 查看宿主版本、运行时框架与 `HostApiVersion` |
| `dotrack plugin <init\|install\|upgrade\|link\|unlink\|list\|info\|enable\|disable\|uninstall>` | 插件脚手架、安装/升级回滚、本地开发直连与启停管理 |
| `dotrack source <add\|remove\|list\|enable\|disable>` | 管理公有/私有 NuGet 源与本地目录源 |
| `dotrack config <get\|set\|unset\|list\|reset\|path>` | 管理多 Profile 分层配置（敏感键默认掩码） |
| `dotrack doctor [--skip-network] [--strict]` | 校验路径权限、配置、插件 SHA-256 完整性与命令索引 |
| `dotrack completion <powershell\|bash\|zsh>` | 生成 Shell 自动补全脚本 |

## 5 包结构

| 包名 | 职责 |
| --- | --- |
| `Dotrack.Abstractions` | 公共契约（`HostApiVersion 0.2`：命令、输出、标准流、密钥存储与插件元数据） |
| `Dotrack.Core` | 命令引擎、多 Profile 分层配置、脱敏日志、跨平台密钥存储与 `DotrackHostBuilder` |
| `Dotrack.Plugins` | 插件清单校验、`AssemblyLoadContext` 懒加载、随包 `[bundled]` 发现、NuGet 客户端与 `doctor` |
| `Dotrack.Sdk` | 插件自动打包 MSBuild 目标与 `MetadataLoadContext` 静态契约扫描 |
| `Dotrack.Host` | 官方 `dotrack` CLI 入口 |

## 源码构建与验证

环境要求：.NET 10 SDK（见 `global.json`），双目标输出 `net8.0` 与 `net10.0`。

```bash
dotnet build Dotrack.sln -c Release
dotnet test Dotrack.sln -c Release --no-build
bash scripts/verify-e2e.sh      # 在隔离 DOTRACK_HOME 下运行打包 → 脚手架 → 安装 → doctor 全链路验证
```

## 文档与示例

- [使用手册](docs/usage/README.zh-CN.md) — 面向终端用户的安装、插件管理、私有源认证与排障指南
- [插件开发手册](docs/plugin-development.zh-CN.md)
- [私有源、配置与运维指南](docs/private-sources-and-ops.zh-CN.md)
- [架构设计](docs/architecture.zh-CN.md)
- [范围边界与路线图](docs/roadmap.zh-CN.md)
- [最小插件与白标宿主示例](samples/README.zh-CN.md)（[MinimalPlugin](samples/MinimalPlugin/README.zh-CN.md) / [WhiteLabelHost](samples/WhiteLabelHost/README.zh-CN.md)）
- [仓库开发约定](AGENTS.zh-CN.md)

## 贡献、安全与许可证

- [参与贡献指南](CONTRIBUTING.zh-CN.md)
- [安全策略](SECURITY.zh-CN.md)
- [MIT 许可证](LICENSE)
