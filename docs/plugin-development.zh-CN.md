[English](plugin-development.md) | 简体中文

# Dotrack 插件开发手册

本手册面向 Dotrack 插件开发者，覆盖从脚手架初始化、声明式命令编写、DI/配置注入、本地直连调试到 `Dotrack.Sdk` 自动双目标打包发布的完整流程。所有命令示例与选项均与当前代码实测一致。

## 1. 快速初始化插件工程

使用 `dotrack plugin init` 一键生成支持 `net8.0;net10.0` 双目标的插件工程：

```bash
dotrack plugin init Acme.EchoPlugin \
  --dir ./Acme.EchoPlugin \
  --command echo-msg \
  --sdk-version 0.0.3
```

常用选项：

- `--dir` / `--output-dir <dir>`：目标生成目录（默认 `./<name>`，避免与全局 `--output text|json` 冲突）
- `--command <name>`：顶层命令名（不得使用宿主保留名 `version`/`config`/`source`/`plugin`/`doctor`/`completion`/`__complete`/`help`）
- `--sdk-version <version>`：`Dotrack.Sdk` NuGet 包版本（默认跟随当前 Dotrack 宿主版本 `0.0.3`，对应 `HostApiVersion 0.2`）
- `--force`：允许覆盖目标目录已有文件

生成的 `.csproj` 只需引用 `Dotrack.Sdk`（自动传递 `Dotrack.Abstractions` 并激活 MSBuild 打包与静态扫描）：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net8.0;net10.0</TargetFrameworks>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <PackageId>Acme.EchoPlugin</PackageId>
    <Version>0.1.0</Version>
    <Description>Dotrack plugin 'Acme.EchoPlugin'.</Description>
    <PackageReadmeFile>README.md</PackageReadmeFile>
    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Dotrack.Sdk" Version="0.0.3" />
  </ItemGroup>

  <ItemGroup>
    <None Include="README.md" Pack="true" PackagePath="\" />
  </ItemGroup>
</Project>
```

## 2. 编写插件入口（`IDotrackPlugin`）

每个插件程序集**必须且只能公开恰好一个**非抽象 `IDotrackPlugin` 实现，并用 `[PluginMetadata]` 标注元数据：

```csharp
using Dotrack.Abstractions.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Acme.EchoPlugin;

[PluginMetadata("Acme.EchoPlugin", DisplayName = "Echo Plugin", Description = "Echo messages.")]
public sealed class EchoPlugin : IDotrackPlugin
{
    public void Configure(IPluginBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // 严禁在 Configure 阶段调用 builder.Services.BuildServiceProvider()
        // 如需读取配置，直接访问 builder.Configuration 或在服务/命令中注入 IConfiguration
        builder.Services.AddSingleton<EchoFormatter>();
        builder.AddCommand<EchoCommand>();
    }
}
```

关键红线：

- **禁止提前 `BuildServiceProvider()`**：宿主在收集完所有服务注册后统一单次构建 DI 容器，插件可在命令构造函数中直接注入已注册服务、`IConfiguration`、`ILogger<T>` 等。
- **禁止引用宿主内部包**：插件只能依赖 `Dotrack.Abstractions`，严禁引用 `Dotrack.Core`、`Dotrack.Plugins` 或 `Dotrack.Host`（构建/打包期 `DOTRACK001` 会自动阻断）。

## 3. 声明式命令、参数与多级命令树

### 3.1 顶层命令与子命令

- 顶层命令继承 `CommandBase` 并标注 `[Command("name", Aliases = [...], Description = "...")]`；
- 子命令继承 `CommandBase<TParent>`（或标注 `[ParentCommand(typeof(TParent))]`），支持任意深度嵌套；
- 仅作为分组的父命令无需覆写 `ExecuteAsync`：用户直接调用父命令时，宿主自动渲染帮助至 `stdout` 并返回 `0`。

```csharp
using System.ComponentModel.DataAnnotations;
using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;

namespace Acme.EchoPlugin;

[Command("echo-msg", Aliases = ["em"], Description = "Echo a message.")]
public sealed class EchoCommand(EchoFormatter formatter) : CommandBase, IValidatableObject
{
    // 位置参数强制显式 Order（从 0 起连续递增，多值集合仅允许位于最大 Order）
    [Argument(0, "message", Description = "Message text.", Required = true)]
    public string Message { get; set; } = string.Empty;

    // 兼容 "-k|--key" 管道模板，支持大小写敏感短选项（-O 与 -o 互不冲突）与多字母短别名（如 -pv）
    [Option("-r|--repeat", Description = "Repeat count (1..10).")]
    [Range(1, 10)]
    public int Repeat { get; set; } = 1;

    [Option("-u|--uppercase", Description = "Convert text to uppercase.")]
    public bool Uppercase { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Message))
        {
            yield return new ValidationResult("Message cannot be whitespace.", [nameof(Message)]);
        }
    }

    public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var formatted = formatter.Format(Message, Uppercase);
        var lines = Enumerable.Repeat(formatted, Repeat).ToArray();

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteJson(new { Message = formatted, Repeat, Lines = lines });
            return Task.FromResult(ExitCodes.Success);
        }

        foreach (var line in lines)
        {
            context.Output.WriteResultLine(line);
        }

        return Task.FromResult(ExitCodes.Success);
    }
}
```

### 3.2 流隔离、校验、日志级别与退出码

- **`stdout` vs `stderr` 与即时刷新**：业务结果一律经 `context.Output.WriteResultLine(...)` / `WriteJson(...)` 写入 `stdout`；警告、错误与 `ILogger<T>` 诊断一律走 `stderr`，确保 `--output json` 管道输出绝对纯净。长驻或流式输出命令可显式调用 `context.Output.Flush()` 同步刷新 `StandardOutput` 与 `StandardError`。
- **可配 `stderr` 日志级别（`logging:level`）**：宿主默认最低日志级别为 `Warning`；用户可通过配置键 `logging:level` 或环境变量 `DOTRACK_LOGGING__LEVEL` 调整（支持 `Trace`、`Debug`、`Information`、`Warning`、`Error`、`Critical`、`None`；非法值返回退出码 `2`）。启用 `--verbose` 时最低级别保证不高于 `Debug`（且不会降级显式配置的 `Trace`）。所有 `ILogger` 行写入 `stderr` 后自动 `Flush()`，不污染 `stdout`。
- **参数校验**：执行前自动运行 `DataAnnotations` 与 `IValidatableObject`；业务侧也可抛出 `CommandUsageException` 明确归因用法错误。
- **退出码契约**：
  - `ExitCodes.Success` (`0`)：正常完成
  - `ExitCodes.RuntimeError` (`1`)：运行期未捕获异常或一般错误
  - `ExitCodes.UsageError` (`2`)：参数解析、类型转换、校验或 `CommandUsageException`
  - `ExitCodes.Cancelled` (`130`)：未捕获的 `OperationCanceledException` / `Ctrl+C` / `SIGINT` / `SIGTERM` 取消中断
  - **任意 `0–255` 自定义退出码透传**：包装/转发型命令可直接从 `ExecuteAsync` 返回被调用工具的退出码（如 `42`、`127`、`255`），宿主原样传播至 OS 进程退出码；捕获取消信号做优雅收尾后，也可显式返回目标退出码或重新抛出 `OperationCanceledException`（映射为 `130`）。
- **子命令局部遮蔽 `--output`**：宿主全局选项不占用任何单字母短选项；若子命令需声明 `-o|--output <file>`（例如下载文件），局部 `--output` 自动优先且用户仍可用 `--output-format json` 控制输出格式。

### 3.3 标准输入与原始二进制流（`ICommandStreams`）

需要读取管道 `stdin` 或收发原始二进制数据（含 `\0` 及非 UTF-8 字节）时，通过 `context.Streams`（或构造函数注入 `ICommandStreams`）访问，**切勿直接调用静态 `Console.In` / `Console.OpenStandard*`**，以保持单元测试与白标宿主零控制台静态耦合：

```csharp
using Dotrack.Abstractions.Commands;

[Command("pipe", Description = "Copy raw binary stdin to stdout.")]
public sealed class PipeCommand : CommandBase
{
    public override async Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        // 若此前写入过文本输出，切换至原始二进制流前必须先刷新，避免缓冲错序
        context.Output.Flush();

        using var input = context.Streams.OpenStandardInput();
        using var output = context.Streams.OpenStandardOutput();
        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        return ExitCodes.Success;
    }
}
```

使用约定：

- 重定向探测：`context.Streams.IsInputRedirected`、`IsOutputRedirected`、`IsErrorRedirected`；文本标准输入使用 `context.Streams.StandardInput`。
- **文本与原始流混用约定**：同一命令调用中建议“文本输出（`context.Output`）与原始二进制流（`OpenStandardOutput()` / `OpenStandardError()`）二选一”；若必须先写文本再写原始字节流，切换前务必调用 `context.Output.Flush()`。同样，不要在同一调用中交错读取 `StandardInput` 与 `OpenStandardInput()`。

### 3.4 `--` 参数透传契约

包装或远程转发类命令可在命令行使用 `--` 分隔宿主/插件参数与透传目标参数：

```bash
dotrack run-proxy --output json -t env-a -- --help -h --version --output yaml --no-plugin -- nested
```

- `--` 之前的宿主全局选项（如 `--output json`、`--profile`、`--verbose`）与命令自身选项（如 `-t env-a`）照常生效；
- `--` 之后的全部 token（包括 `--help`、`-h`、`--version`、`--output`、`--profile`、`--verbose`、`--no-plugin`、未知选项及内嵌 `--`）均不会被 Stage 0 或命令引擎拦截，而是原样透传给命令执行体；
- 命令可通过两种方式接收透传 token：
  1. 在特性上声明 `[Command("run-proxy", AllowUnmatchedTokens = true)]`，并在执行体读取 `context.UnmatchedTokens`；
  2. 声明末尾变长位置参数（如 `[Argument(0, "args")] public string[] Args { get; set; } = [];`）。

### 3.5 作用域隔离机密存储（`ISecretStore`）

业务插件严禁将 Token、密码等敏感凭据明文写入 `config.json`。通过 `context.Secrets`（或构造函数注入 `ISecretStore`）即可复用 Dotrack 跨平台机密存储能力：

```csharp
using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Security;

const string scope = "acme.echo-plugin";
context.Secrets.SetSecret(scope, "api-token", tokenValue, new SecretStoreOptions
{
    // 无头 Linux/容器缺少可用 Keyring 时默认抛 SecretStoreException 拒绝静默明文落盘；
    // 仅在用户显式同意时才设为 true，以 POSIX 0600 原子落盘
    AllowClearTextFallback = allowClearTextFallback,
});

var token = context.Secrets.TryGetSecret(scope, "api-token");
var keys = context.Secrets.ListKeys(scope);
context.Secrets.DeleteSecret(scope, "api-token");
```

安全边界与约束：

- **独立作用域目录**：持久化位于 `<ConfigDir>/secrets/<scope>.json`，与宿主 NuGet 源 `<ConfigDir>/credentials.json` 严格物理隔离；
- **`scope` 命名规则**：仅允许 `^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$` 且禁止包含 `..` 或路径分隔符（自动归一化为小写），推荐使用插件包 ID 或固定插件前缀；
- **跨平台保护与异常处理**：Windows 使用当前用户 DPAPI 加密；非 Windows 优先使用宿主注入的 `ISecretKeyring`，无可用 Keyring 时默认抛出 `SecretStoreException`，调用方应向用户提示优先使用环境变量或在明确确认后开启 `AllowClearTextFallback = true`（POSIX `0600` 原子写入，读取权限过宽时自动向 `stderr` 告警）。

## 4. 依赖隔离与 5 程序集共享白名单

Dotrack 使用 .NET 原生 `AssemblyLoadContext` + `AssemblyDependencyResolver`（读取插件自身的 `.deps.json`）加载每个插件：

1. **宿主共享白名单（仅 5 个程序集，版本基线 `8.0.x`）**：
   - `Dotrack.Abstractions.dll`
   - `Microsoft.Extensions.DependencyInjection.Abstractions.dll`
   - `Microsoft.Extensions.Configuration.Abstractions.dll`
   - `Microsoft.Extensions.Logging.Abstractions.dll`
   - `Microsoft.Extensions.Primitives.dll`
2. **第三方依赖完全隔离**：插件中引用的 `Refit`（含源生成器接口）、`Newtonsoft.Json`、不同版本驱动库以及 `runtimes/<rid>/native/` 原生库，全部隔离在插件专属 `PluginLoadContext` 中加载，与宿主及其他插件互不冲突。
3. **`Dotrack.Sdk` 自动剥离**：打包时自动从 `dotrack/<tfm>/` 中排除上述 5 个白名单 DLL，同时完整保留其余依赖与 `.deps.json`。

## 5. 本地开发调试（`plugin link` / `unlink`）

构建插件时，`Dotrack.Sdk` 会在每个 TFM 的输出目录自动生成本地 `dotrack-plugin.json`，可直接直连宿主调试而无需每次打包：

```bash
# 1. 构建插件
dotnet build ./Acme.EchoPlugin/Acme.EchoPlugin.csproj -c Release

# 2. 直连目标 TFM 输出目录（对应当前宿主运行的 .NET 8 或 .NET 10）
dotrack plugin link ./Acme.EchoPlugin/bin/Release/net10.0

# 3. 直接执行插件命令
dotrack echo-msg "Hello from link" --output json

# 4. 解绑（仅移除注册表与命令索引，绝不删除本地源码/构建目录）
dotrack plugin unlink Acme.EchoPlugin
```

> 提示：修改代码重新 `dotnet build` 后，重新执行 `dotrack plugin link` 可同步更新校验和与命令摘要（若仅更改命令实现未增删顶层命令，也需保持 `dotrack-plugin.json` 的 SHA-256 与磁盘一致，重新构建会自动刷新本地清单）。

## 6. 自动打包与静态扫描错误码（`Dotrack.Sdk`）

执行 `dotnet pack -c Release` 时，`Dotrack.Sdk` 会使用 `System.Reflection.MetadataLoadContext` **只读静态扫描**（绝不执行插件代码），自动生成包根 `dotrack-plugin.json`、`<packageType name="DotrackPlugin" />`、`dotrack/<tfm>/` 双目标载荷与确定性 SHA-256 校验和（零 `NU5100`/`NU5128` 警告）：

```bash
dotnet pack ./Acme.EchoPlugin/Acme.EchoPlugin.csproj -c Release -o ./artifacts
```

静态扫描错误码对照：

| 错误码 | 含义 | 修复方式 |
| --- | --- | --- |
| `DOTRACK001` | 插件误引用了宿主内部程序集（`Dotrack.Core`/`Plugins`/`Host`） | 移除内部包引用，仅保留 `Dotrack.Sdk` / `Dotrack.Abstractions` |
| `DOTRACK002` | 未找到公开非抽象 `IDotrackPlugin` 入口类 | 添加实现 `IDotrackPlugin` 的 `public` 非抽象类 |
| `DOTRACK003` | 程序集包含多个 `IDotrackPlugin` 入口类 | 合并为唯一插件入口类 |
| `DOTRACK004` | 顶层 `[Command]` 命令名或别名冲突（或与宿主保留命令冲突） | 修改重名命令或别名 |

## 7. 双目标发布与版本兼容建议

- 推荐在 `.csproj` 中保持 `<TargetFrameworks>net8.0;net10.0</TargetFrameworks>`，确保 `.NET 8` 与 `.NET 10` 宿主均能命中原生目标；
- 当前 Dotrack `0.0.3` 对应 `HostApiVersion 0.2`（`0.x` 孵化阶段按 `Major.Minor` 严格匹配，请使用 `Dotrack.Sdk 0.0.3` 构建插件）；
- 仅面向 `net8.0` 的插件也可在 `net10.0` 宿主上自动回退运行；仅面向 `net10.0` 的插件在 `net8.0` 宿主安装或加载时会被明确拦截并提示需 `.NET 10` 运行时；
- 参考完整最小示例：[samples/MinimalPlugin](../samples/MinimalPlugin/README.zh-CN.md)。
