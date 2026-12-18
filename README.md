# Dotrack

基于现代 .NET（双 LTS：`net8.0` 与 `net10.0`）的模块化、插件化 CLI 平台底座。

Dotrack 提供统一的命令行宿主（`dotrack` 全局工具及可嵌入白标底座）、声明式命令开发与打包 SDK、基于 `NuGet.Protocol` 的公有/私有源分发体系、`AssemblyLoadContext` 依赖隔离按需懒加载运行时、多 Profile 分层配置、Shell 自动补全与 `doctor` 全链路诊断。本仓库仅承载平台底座、`tests/` 契约假插件与 `samples/` 最小示例，不包含任何具体业务插件。

## 一行安装 `dotrack`（免装 `.NET SDK`）

无需预装 `.NET SDK` 或 `dotnet tool`，直接安装自包含单文件 `dotrack` 宿主（内含完整 BCL 运行时，支持动态加载外部 NuGet 插件，默认强校验 GitHub Release `checksums.txt` SHA-256）：

**Linux / macOS（POSIX `sh`）：**

```bash
curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | sh
dotrack plugin install dotrack-mirror-plugin
```

也可在安装时顺带安装插件或指定版本/目录：

```bash
curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | \
  sh -s -- --with dotrack-mirror-plugin
```

**Windows（PowerShell 5.1+ / pwsh 7+）：**

```powershell
irm https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.ps1 | iex
dotrack plugin install dotrack-mirror-plugin
```

通过 `irm ... | iex` 管道执行时，可通过环境变量指定版本、目录或顺带安装插件（下载脚本本地执行亦支持 `-Version` / `-InstallDir` / `-With` 参数）：

```powershell
$env:DOTRACK_WITH = 'dotrack-mirror-plugin'
irm https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.ps1 | iex
```

> 开发者可选方式：若本机已安装 .NET 8/10 SDK，亦可通过 NuGet.org 全局工具安装：
> ```bash
> dotnet tool install -g Dotrack.Host
> ```

## 5 包架构一览

| NuGet 包 | 定位 | 依赖关系 | 目标框架 |
| --- | --- | --- | --- |
| `Dotrack.Abstractions` | 极简稳定公共契约（`HostApiVersion 0.2`：命令、输出、`ICommandStreams`、`ISecretStore`、插件、宿主元数据；零解析库与零 NuGet 依赖） | 仅 `Microsoft.Extensions.{DI,Configuration,Logging}.Abstractions` (`8.0.x`) | `net8.0;net10.0` |
| `Dotrack.Core` | 命令引擎（内封 `System.CommandLine` 2.0，支持 `--` 透传）、标准流、5 层多 Profile 配置与 `logging:level`、跨平台 `ISecretStore`、脱敏、Shell 补全与 `DotrackHostBuilder` | `Dotrack.Abstractions` | `net8.0;net10.0` |
| `Dotrack.Plugins` | Manifest Schema v1、原生 ALC 懒加载运行时、`NuGet.Protocol` 私有源客户端、跨平台凭据、脚手架与 `doctor` | `Dotrack.Abstractions`（严禁反向依赖 `Core`/`Host`/`Sdk`） | `net8.0;net10.0` |
| `Dotrack.Sdk` | 插件自动打包 MSBuild `.props`/`.targets`（默认 `HostApiVersion 0.2` / `0.0.2`）与 `MetadataLoadContext` 只读静态扫描 Task | `Dotrack.Abstractions`（不污染插件运行输出） | `net8.0;net10.0` |
| `Dotrack.Host` | 官方 `dotrack` `dotnet tool` 极薄入口与 `Ctrl+C`/`SIGINT` → `130` 信号桥接 | `Dotrack.Core` + `Dotrack.Plugins` | `net8.0;net10.0` |

## 环境要求

- **构建环境**：.NET 10 SDK（`10.0.100+`，见 `global.json`）
- **运行目标**：.NET 8 LTS (`net8.0`) 或 .NET 10 LTS (`net10.0`)

## 5 分钟快速上手（端到端闭环）

以下命令可在隔离的 `DOTRACK_HOME` 下完成“打包安装宿主 → 脚手架创建插件 → 打包推送至本地目录源 → 安装运行 → `doctor` 诊断”全链路：

```bash
# 1. 构建并打包 5 个核心 NuGet 包到本地目录
bash scripts/pack-release.sh --output ./artifacts/feed

# 2. 在独立目录安装 dotrack CLI 工具
dotnet tool install Dotrack.Host \
  --tool-path ./artifacts/tools \
  --add-source ./artifacts/feed \
  --version 0.0.2

export PATH="$(pwd)/artifacts/tools:$PATH"
export DOTRACK_HOME="$(pwd)/artifacts/home"

# 3. 脚手架创建双目标插件项目（默认自动对齐当前宿主版本）
dotrack plugin init Acme.HelloPlugin \
  --dir ./artifacts/Acme.HelloPlugin \
  --command hello-demo

# 4. 打包新插件至本地目录源（通过本地 feed 解析 Dotrack.Sdk）
dotnet pack ./artifacts/Acme.HelloPlugin/Acme.HelloPlugin.csproj \
  -c Release \
  -o ./artifacts/plugin-feed \
  -p:RestoreAdditionalProjectSources="$(pwd)/artifacts/feed"

# 5. 注册本地目录源（离线演练可先禁用 nuget.org）并按 Package ID 安装
dotrack source disable nuget.org
dotrack source add local-plugins ./artifacts/plugin-feed
dotrack plugin install Acme.HelloPlugin --source local-plugins

# 6. 执行插件命令（text 与纯净 json 输出）并运行全链路自检
dotrack hello-demo Dotrack
dotrack hello-demo Dotrack --output json
dotrack doctor --skip-network --output json
```

也可直接运行自动化脚本一键复现上述闭环：

```bash
bash scripts/verify-e2e.sh
```

## 内置命令速查

所有内置管理命令均受 `--no-plugin` 保护（即使业务插件全部跳过或受损仍可排障卸载），并统一支持全局选项 `--output <text|json>`、`--output-format <text|json>`、`--profile <name>`、`--verbose`、`--no-plugin`、`--` 参数原样透传、分层日志级别（`logging:level` / `DOTRACK_LOGGING__LEVEL`，仅写 `stderr`）与标准退出码（`0` 成功、`1` 运行错误、`2` 用法/校验错误、`130` 取消中断；包装/转发类插件命令亦可原样透传任意 `0–255` 自定义退出码）：

| 命令组 | 子命令 | 说明 |
| --- | --- | --- |
| `version` / `--version` | — | 输出宿主应用名、命令名、版本、运行时框架、`hostApiVersion` 与 OS/架构 |
| `config` | `get` / `set` / `unset` / `list` / `reset` / `path` | 5 层多 Profile 配置管理；支持 `--show-source`、`--base`、`--format table\|env`、敏感键默认掩码与 `--reveal` |
| `source` | `add` / `remove` / `list` / `enable` / `disable` | 管理 `<ConfigDir>/sources.json`（公有/私有 NuGet V3/V2 与本地目录源）及零明文凭据引用 |
| `plugin` | `init` / `install` / `upgrade` / `link` / `unlink` / `list` / `info` / `enable` / `disable` / `uninstall` | 脚手架、本地/远程原子安装与升级回滚、本地开发直连与状态管理 |
| `doctor` | — | 零 ALC 加载全链路诊断（路径/`0600` 权限、配置、源连通、插件 SHA-256、命令索引、降级汇总），支持 `--skip-network`、`--strict`、`--timeout`、`--nuget-config` |
| `completion` | `<powershell\|bash\|zsh>` | 生成对应 Shell 自动补全脚本（动态补全内置命令与已安装插件顶层命令，零 ALC 加载） |

## 仓库目录与导航

- `src/`：5 个核心项目源码（`Dotrack.Abstractions`、`Dotrack.Core`、`Dotrack.Plugins`、`Dotrack.Sdk`、`Dotrack.Host`）
- `tests/`：4 套双目标测试项目与 `tests/TestPlugins/` 契约假插件（假插件不纳入 `Dotrack.sln`，绝不随主包发布）
- `samples/`（通过独立解决方案 [samples/Dotrack.Samples.sln](samples/README.md) 统一管理，不混入主发行包）：
  - [samples/MinimalPlugin](samples/MinimalPlugin/README.md)：最小双目标插件示例（DI、配置、`text|json` 与 `Dotrack.Sdk` 自动打包）
  - [samples/WhiteLabelHost](samples/WhiteLabelHost/README.md)：自定义品牌白标宿主示例（`AcmeCli` / `acme` / `ACME_`）
- `scripts/`：
  - `scripts/publish-host-binaries.sh`：6 平台（`linux/win/osx` × `x64/arm64`）自包含单文件宿主发布打包与 `checksums.txt` 生成脚本
  - `scripts/install.sh` / `scripts/install.ps1`：Linux/macOS 与 Windows 一行安装脚本（强校验 SHA-256、支持 `--with`/`-With` 顺带安装插件）
  - `scripts/pack-release.sh`：双目标构建、测试与 5 主包发布打包脚本（输出 SHA-256 摘要）
  - `scripts/verify-e2e.sh`：全新隔离环境 5 分钟端到端闭环验证脚本
- 文档索引：
  - [插件开发手册](docs/plugin-development.md)
  - [私有源、配置与运维指南](docs/private-sources-and-ops.md)
  - [架构设计](docs/architecture.md)
  - [范围边界与演进路线图](docs/roadmap.md)
  - [前代原型复盘（devcloud-cli / pomelo-cli）](docs/background-audit.md)
  - [仓库开发约定](AGENTS.md)

## 当前状态与范围边界

- **已实现（M1–M4 及 `v0.0.2` / `HostApiVersion 0.2` 底座增强全部交付并通过双目标验收）**：5 包分层架构、`Dotrack.Core` 命令引擎（含 `--` 参数透传、可注入 `ICommandStreams`、`IOutputWriter.Flush()`、分层 `logging:level`、作用域隔离 `ISecretStore` 与 5 层配置脱敏）、`Dotrack.Sdk` 自动打包与静态扫描、`Dotrack.Plugins` 隔离运行时与 `NuGet.Protocol` 私有源全生命周期、`doctor` 全链路自检、PowerShell/Bash/Zsh 自动补全、`plugin init` 脚手架、`samples/` 双目标示例及打包/CI 基线。
- **明确非目标（Non-Goals）**：本仓库不包含任何业务插件，不构建 Web 插件市场或服务端控制面，不做跨语言进程外插件协议、后台静默自更新或 OS 级进程沙箱。
