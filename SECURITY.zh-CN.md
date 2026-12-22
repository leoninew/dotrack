[English](SECURITY.md) | 简体中文

# 安全策略

## 支持的版本

仅对 `develop` 分支上的最新正式版本提供安全修复：

| 版本 | 是否支持 |
| --- | --- |
| `0.0.3`（最新） | 是 |
| `< 0.0.3` | 否 |

## 报告安全漏洞

请**不要**在公开的 GitHub Issue、Pull Request 或 Discussion 中披露安全漏洞。

请通过 **GitHub 私密漏洞报告**（在 `leoninew/dotrack` 仓库进入 `Security` → `Advisories` → `Report a vulnerability`）提交，或直接邮件联系维护者 `leoninewang@outlook.com`。

报告中请尽量包含：
- 受影响的版本（`dotrack version --output json`）、操作系统与运行时框架（`net8.0` / `net10.0`）。
- 最小复现步骤或 PoC。
- 影响评估及可能的缓解建议。

我们力争在 **72 小时**内确认收到，并在 **7 天**内给出研判结果与修复计划。

## 安全范围说明

属于 `dotrack` 安全范围：
- 插件清单与 SHA-256 完整性校验（`dotrack-plugin.json`、`filesHash`、`doctor`）。
- 插件隔离与安装边界（`AssemblyLoadContext`、NuGet 包解压路径穿越 / Zip-Slip 防护）。
- 密钥存储（`ISecretStore`：Windows DPAPI、macOS Keychain、Linux Secret Service 及显式 `0600` 文件兜底）与敏感配置/日志脱敏。
- 安装脚本校验（`scripts/install.sh`、`scripts/install.ps1` 的 SHA-256 校验逻辑）。

不属于安全范围：
- 用户显式安装并启用第三方恶意插件后的主动恶意行为（Dotrack 提供程序集依赖隔离，而非操作系统级沙箱）。
