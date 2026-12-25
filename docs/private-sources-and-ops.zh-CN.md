[English](private-sources-and-ops.md) | 简体中文

# Dotrack 私有源、配置与运维指南

本手册面向团队运维与终端用户，覆盖私有 NuGet 源管理、5 级跨平台凭据体系、插件安装/升级/回滚、5 层多 Profile 分层配置与脱敏、Shell 自动补全、白标宿主嵌入及 `doctor` 全链路排障。

## 1. NuGet 源管理（`dotrack source`）

Dotrack 在 `<ConfigDir>/sources.json` 中维护独立的受管源列表。首次运行时自动初始化默认公有源 `nuget.org`（`https://api.nuget.org/v3/index.json`），支持随时禁用或删除（删除后不会重复回种）。

```bash
# 查看已配置源（不回显任何明文凭据；可加 --nuget-config 合并展示 opt-in 源）
dotrack source list
dotrack source list --output json

# 添加公有/私有 HTTP V3/V2 Feed 或本地目录源
dotrack source add corp-feed https://pkgs.corp.example/v3/index.json \
  --auth basic \
  --username ci-bot \
  --secret-ref env:CORP_NUGET_PAT

dotrack source add local-feed ./artifacts/plugin-feed

# 启停与删除（remove 会同步清理凭据库中的对应凭据）
dotrack source disable nuget.org
dotrack source enable corp-feed
dotrack source remove corp-feed
```

`source add` 核心选项：

- `--auth <none|basic|apikey|bearer>`：认证方式
- `--username <name>`：Basic / PAT 用户名（非敏感）
- `--secret-ref env:<VAR>`：在 `sources.json` 中仅存环境变量引用（严禁写入裸明文密码）
- `--api-key-header <header>`：自定义 API Key 请求头（默认 `X-NuGet-ApiKey`）
- `--password-stdin` / `--password-env <VAR>`：读取凭据并安全存入本机 `ICredentialStore`
- `--store-password-in-clear-text`：仅在无桌面 Keyring 的无头环境中显式确认写入 POSIX `0600` 权限 `<ConfigDir>/credentials.json`
- `--protocol <2|3>`：NuGet 协议版本（默认 `3`；本地目录源自动适配扁平 V2 与分层 V3）

## 2. 5 级跨平台凭据解析链

执行需要认证的 `plugin install` / `plugin upgrade` / `doctor` 时，凭据按以下严格优先级（高 → 低）解析：

1. **命令级安全输入**：`--password-stdin` 或 `--password-env <VAR>`
2. **约定环境变量**：`<PREFIX>SOURCE_<NORMALIZED_NAME>_USERNAME` / `_PASSWORD` / `_TOKEN` / `_API_KEY` / `_API_KEY_HEADER`（源名大写且非 `[A-Z0-9]` 转为 `_`，例如 `corp-feed` 对应 `DOTRACK_SOURCE_CORP_FEED_PASSWORD`），同时兼容标准 NuGet 的 `NuGetPackageSourceCredentials_<Name>`
3. **`sources.json` 引用**：`secretRef: "env:<VAR>"`
4. **本机凭据库（`ICredentialStore`）**：
   - Windows：DPAPI（`CurrentUser`）密文存 `<ConfigDir>/credentials.json`
   - macOS / Linux：系统 Keyring；无头/CI 环境默认拒绝静默落盘并提示改用 `env:`，仅在显式 `--store-password-in-clear-text` 时写 `0600` 文件，读取若发现权限过宽会向 `stderr` 输出 `chmod 600` 告警
5. **可选 `nuget.config` 兼容（默认关闭）**：仅当传入 `--nuget-config <path>`、设置 `DOTRACK_NUGET_CONFIG` 或配置 `plugins:useNuGetConfig=true` 时启用，支持 `%ENV%` 展开与 `NuGetPackageSourceCredentials_<Name>`

### 主流私有 NuGet 源对接示例

```bash
# GitHub Packages (Basic / PAT)
export DOTRACK_SOURCE_GITHUB_USERNAME="your-github-user"
export DOTRACK_SOURCE_GITHUB_PASSWORD="ghp_your_token"
dotrack source add github https://nuget.pkg.github.com/YOUR_ORG/index.json --auth basic

# Nexus / Artifactory / Azure Artifacts (API Key 或 Bearer Token)
dotrack source add nexus https://nexus.corp.example/repository/nuget-group/index.json \
  --auth apikey \
  --api-key-header X-NuGet-ApiKey \
  --secret-ref env:NEXUS_API_KEY

dotrack source add internal-bearer https://feed.corp.example/v3/index.json \
  --auth bearer \
  --secret-ref env:CORP_BEARER_TOKEN

# BaGet / 本地目录源
dotrack source add baget http://127.0.0.1:5555/v3/index.json
dotrack source add offline-dir /srv/dotrack-plugins
```

> 安全约束：`sources.json` 严禁存放明文密钥；所有命令输出、JSON 报告及 `401`/`403` 诊断错误均不会回显密码、Token、API Key 或 Basic Base64 载荷。业务插件通过 `ISecretStore` 持久化的业务机密独立存放在 `<ConfigDir>/secrets/<scope>.json`，与宿主 NuGet 源 `<ConfigDir>/credentials.json` 严格物理隔离（同样遵循 Windows DPAPI / 可注入 Keyring / 无头默认拒绝静默明文 / 显式确认后 POSIX `0600` 原子写入及宽权限 `stderr` 告警语义）。

## 3. 插件安装、升级、回滚与卸载

```bash
# 从已配置源按 Package ID 安装（默认最新稳定版）
dotrack plugin install Acme.HelloPlugin
dotrack plugin install Acme.HelloPlugin --version 1.0.0 --source corp-feed
dotrack plugin install Acme.HelloPlugin --prerelease --no-cache

# 从离线 .nupkg 安装
dotrack plugin install ./Acme.HelloPlugin.1.0.0.nupkg

# 升级单个插件或全部已装插件（--all 自动跳过 plugin link 本地直连插件）
dotrack plugin upgrade Acme.HelloPlugin --no-cache
dotrack plugin upgrade --all --output json

# 查看状态、启停与卸载（uninstall 自动清理历史版本目录与下载缓存）
dotrack plugin list --output json
dotrack plugin info Acme.HelloPlugin
dotrack plugin disable Acme.HelloPlugin
dotrack plugin enable Acme.HelloPlugin
dotrack plugin uninstall Acme.HelloPlugin
```

原子性与回滚保障：下载后先解压至临时 staging 目录完成 Manifest Schema v1、`hostApiVersion`、目标框架（`net8.0`/`net10.0`）、SHA-256 校验和与顶层命令冲突预检，再原子替换版本目录并更新 `plugins.json` 与 `command-index.json`；任何环节失败均自动回滚并保持旧版本完好可用。

## 4. 5 层多 Profile 配置与敏感项脱敏

### 4.1 路径规范

设置 `DOTRACK_HOME`（或白标 `<PREFIX>HOME`）时收敛于其下：

- 配置：`<HOME>/config`（`config.json`、`profiles/<profile>.json`、`sources.json`、`credentials.json`、插件作用域机密目录 `secrets/<scope>.json`）
- 数据与插件：`<HOME>/data`（`plugins.json`、`command-index.json`、`plugins/<id>/<version>/`）
- 缓存：`<HOME>/cache`（`staging/`、`downloads/`）

未设置 `DOTRACK_HOME` 时遵循平台规范（Windows `%LOCALAPPDATA%/dotrack`、macOS `~/Library/Application Support/dotrack` + `~/Library/Caches/dotrack`、Linux XDG 目录）。

### 4.2 合并优先级（低 → 高）与常用命令

`Defaults` → `Base Config (config.json)` → `Active Profile (profiles/<profile>.json)` → `Environment (DOTRACK_*，__ 映射为 :)` → `CLI 全局选项`

```bash
# 读写配置（默认写入当前 Profile，加 --base 写入基础 config.json）
dotrack config set api:url https://api.staging.example --profile staging
dotrack config set auth:token=my-secret-value api:timeout=30 --profile staging

# 查看配置（敏感键 token/password/secret/apikey/connectionstring/privatekey/credential/pat 默认掩码为 ********）
dotrack config get auth:token --profile staging
dotrack config get auth:token --profile staging --reveal
dotrack config list --profile staging --show-source
dotrack config list --profile staging --format env --reveal

# 查看路径、删除与重置
dotrack config path --output json
dotrack config unset api:timeout --profile staging
dotrack config reset --profile staging --yes

# 控制 stderr 最低日志级别（默认 Warning；支持 Trace/Debug/Information/Warning/Error/Critical/None）
dotrack config set logging:level Information
DOTRACK_LOGGING__LEVEL=Information dotrack <command> --output json
```

> 日志级别说明：`logging:level`（及环境变量 `DOTRACK_LOGGING__LEVEL`）仅控制输出到 `stderr` 的诊断日志（每行即时刷新），绝不污染 `--output json` 的 `stdout`；配置非法级别值将直接返回退出码 `2`（`doctor` 容错回退至 `Warning`）；传入 `--verbose` 时最低级别保证不高于 `Debug`，且不会降级显式配置的 `Trace`。

## 5. Shell 自动补全（PowerShell / Bash / Zsh）

补全直接基于内置命令树与 Stage 1 `command-index.json` 占位索引运行，**零业务插件 ALC 加载**：

```bash
# Bash（可追加至 ~/.bashrc）
eval "$(dotrack completion bash)"

# Zsh（可追加至 ~/.zshrc）
eval "$(dotrack completion zsh)"

# PowerShell（在 PowerShell $PROFILE 中执行）
# dotrack completion powershell | Out-String | Invoke-Expression
```

## 6. `doctor` 全链路诊断与 `--no-plugin` 应急恢复

`dotrack doctor` 全程不加载任何业务插件 ALC，并在 `config.json` 或 `command-index.json` 损坏时仍可正常输出结构化 `text`/`json` 诊断报告：

```bash
# 完整诊断（含 HTTP 源探活，默认 15 秒）
dotrack doctor --timeout 15

# 离线/CI 环境跳过网络源探活，并输出 JSON
dotrack doctor --skip-network --output json

# 严格模式（存在 Warn 如 POSIX 0644 凭据权限时也返回退出码 1）
dotrack doctor --skip-network --strict
```

检查项覆盖：

1. **环境与路径**：5 类目录可读写性 + `credentials.json` POSIX `0600` 权限核查
2. **配置有效性**：`config.json` 与当前 Profile JSON 语法及 `activeProfile` 合法性
3. **源连通性与认证**：`sources.json` 零明文校验、本地目录可读性、HTTP(S) 源探活与 `401`/`403` 零泄露诊断
4. **插件完整性与降级汇总**：目录、Manifest、`hostApiVersion`、TFM、SHA-256 校验与 `degraded` 插件列表
5. **命令索引一致性**：`command-index.json` 缺失、漂移、孤儿路由与命令冲突检测

当某个插件损坏进入 `degraded` 状态时，宿主与其余健康插件不受影响；也可随时使用 `--no-plugin`（或 `DOTRACK_NO_PLUGIN=1`）彻底绕过插件系统进行恢复：

```bash
dotrack --no-plugin plugin list
dotrack --no-plugin plugin uninstall Broken.PluginId
dotrack --no-plugin doctor --skip-network
```

## 7. 白标自定义宿主嵌入

外部团队可直接引用 `Dotrack.Core` 与 `Dotrack.Plugins`（`0.0.4` / `HostApiVersion 0.2`），通过 `DotrackHostBuilder` 自定义应用名、命令名、环境变量前缀（如 `AcmeCli` / `acme` / `ACME_`），按需注入 `UseStandardInput` / `UseStandardStreams` / `UseSecretStore` 等扩展点，复用全套配置、源管理、插件运行时、`doctor` 与 Shell 补全。参见可运行示例 [samples/WhiteLabelHost](../samples/WhiteLabelHost/README.zh-CN.md)。
