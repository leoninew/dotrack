[English](README.md) | 简体中文

# Dotrack 使用手册

Dotrack（命令 `dotrack`）是一个可以通过插件扩展功能的跨平台命令行工具。它自带多环境配置、插件管理、插件源管理、Shell 自动补全和环境自检，具体业务命令通过安装对应插件获取。

## 三步上手

### 1. 安装 Dotrack

Linux / macOS：

```bash
curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | sh
```

Windows（在 PowerShell 中运行）：

```powershell
irm https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.ps1 | iex
```

验证安装成功：

```bash
dotrack version
```

### 2. 安装需要的插件

```bash
dotrack plugin install <plugin-id>
dotrack plugin list
```

如果安装时就已经知道要装哪个插件，也可以在安装脚本里一步完成（详见 [安装与升级](zh-CN/dotrack/安装与升级.md)）。

### 3. 开始使用插件命令

插件安装完成后，它提供的顶层命令会直接出现在 `dotrack` 下，运行 `dotrack --help` 可以看到所有可用命令。

## 手册目录

本手册按「Dotrack 底座」和「Dotrack 插件能力」两部分组织：

### Dotrack 底座

| 文档 | 内容 |
| --- | --- |
| [安装与升级](zh-CN/dotrack/安装与升级.md) | 一键安装脚本、`dotnet tool` 安装、查看版本、升级卸载与数据目录说明 |
| [配置与排障](zh-CN/dotrack/配置与排障.md) | 多环境 Profile 配置、敏感项隐藏、Shell 自动补全、`doctor` 自检与应急恢复 |

### Dotrack 插件能力

| 文档 | 内容 |
| --- | --- |
| [插件管理](zh-CN/plugins/插件管理.md) | 安装、升级、启停、卸载插件，以及本地开发目录直连调试 |
| [插件源与认证](zh-CN/plugins/插件源与认证.md) | 添加私有 NuGet 源或本地目录源，安全配置访问凭据 |
| [开发你的插件](zh-CN/plugins/开发你的插件.md) | 用脚手架创建、调试并打包一个自定义 Dotrack 插件 |

## 常用全局选项

以下选项可用于所有 `dotrack` 命令，放在子命令前后均可：

| 选项 | 说明 |
| --- | --- |
| `--profile <name>` | 指定本次命令使用的配置 Profile |
| `--output text\|json` | 切换输出格式（`--output-format` 等价，适合脚本解析） |
| `--verbose` | 在标准错误（`stderr`）输出更详细的诊断日志 |
| `--no-plugin` | 本次运行跳过所有插件，用于插件异常时排查或卸载 |
