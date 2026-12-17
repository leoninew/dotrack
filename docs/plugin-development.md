# DotRack 插件开发手册

本手册面向 DotRack 插件开发者，覆盖从脚手架初始化、声明式命令编写、DI/配置注入、本地直连调试到 `DotRack.Sdk` 自动双目标打包发布的完整流程。所有命令示例与选项均与当前代码实测一致。

## 1. 快速初始化插件工程

使用 `dotrack plugin init` 一键生成支持 `net8.0;net10.0` 双目标的插件工程：

```bash
dotrack plugin init Acme.EchoPlugin \
  --dir ./Acme.EchoPlugin \
  --command echo-msg \
  --sdk-version 0.0.1
```

常用选项：

- `--dir` / `--output-dir <dir>`：目标生成目录（默认 `./<name>`，避免与全局 `--output text|json` 冲突）
- `--command <name>`：顶层命令名（不得使用宿主保留名 `version`/`config`/`source`/`plugin`/`doctor`/`completion`/`__complete`/`help`）
- `--sdk-version <version>`：`DotRack.Sdk` NuGet 包版本（默认跟随当前 DotRack 宿主版本，如 `0.0.1`）
- `--force`：允许覆盖目标目录已有文件

生成的 `.csproj` 只需引用 `DotRack.Sdk`（自动传递 `DotRack.Abstractions` 并激活 MSBuild 打包与静态扫描）：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net8.0;net10.0</TargetFrameworks>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <PackageId>Acme.EchoPlugin</PackageId>
    <Version>0.1.0</Version>
    <Description>DotRack plugin 'Acme.EchoPlugin'.</Description>
    <PackageReadmeFile>README.md</PackageReadmeFile>
    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="DotRack.Sdk" Version="0.0.1" />
  </ItemGroup>

  <ItemGroup>
    <None Include="README.md" Pack="true" PackagePath="\" />
  </ItemGroup>
</Project>
```

## 2. 编写插件入口（`IDotRackPlugin`）

每个插件程序集**必须且只能公开恰好一个**非抽象 `IDotRackPlugin` 实现，并用 `[PluginMetadata]` 标注元数据：

```csharp
using DotRack.Abstractions.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Acme.EchoPlugin;

[PluginMetadata("Acme.EchoPlugin", DisplayName = "Echo Plugin", Description = "Echo messages.")]
public sealed class EchoPlugin : IDotRackPlugin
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
- **禁止引用宿主内部包**：插件只能依赖 `DotRack.Abstractions`，严禁引用 `DotRack.Core`、`DotRack.Plugins` 或 `DotRack.Host`（构建/打包期 `DOTRACK001` 会自动阻断）。

## 3. 声明式命令、参数与多级命令树

### 3.1 顶层命令与子命令

- 顶层命令继承 `CommandBase` 并标注 `[Command("name", Aliases = [...], Description = "...")]`；
- 子命令继承 `CommandBase<TParent>`（或标注 `[ParentCommand(typeof(TParent))]`），支持任意深度嵌套；
- 仅作为分组的父命令无需覆写 `ExecuteAsync`：用户直接调用父命令时，宿主自动渲染帮助至 `stdout` 并返回 `0`。

```csharp
using System.ComponentModel.DataAnnotations;
using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;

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

### 3.2 流隔离、校验与标准退出码

- **`stdout` vs `stderr`**：业务结果一律经 `context.Output.WriteResultLine(...)` / `WriteJson(...)` 写入 `stdout`；警告、错误与 `ILogger<T>` 诊断一律走 `stderr`，确保 `--output json` 管道输出绝对纯净。
- **参数校验**：执行前自动运行 `DataAnnotations` 与 `IValidatableObject`；业务侧也可抛出 `CommandUsageException` 明确归因用法错误。
- **标准退出码**：
  - `ExitCodes.Success` (`0`)：正常完成
  - `ExitCodes.RuntimeError` (`1`)：运行期错误
  - `ExitCodes.UsageError` (`2`)：参数解析、类型转换、校验或 `CommandUsageException`
  - `ExitCodes.Cancelled` (`130`)：`CancellationToken` / `Ctrl+C` / `SIGINT` 取消中断
- **子命令局部遮蔽 `--output`**：宿主全局选项不占用任何单字母短选项；若子命令需声明 `-o|--output <file>`（例如下载文件），局部 `--output` 自动优先且用户仍可用 `--output-format json` 控制输出格式。

## 4. 依赖隔离与 5 程序集共享白名单

DotRack 使用 .NET 原生 `AssemblyLoadContext` + `AssemblyDependencyResolver`（读取插件自身的 `.deps.json`）加载每个插件：

1. **宿主共享白名单（仅 5 个程序集，版本基线 `8.0.x`）**：
   - `DotRack.Abstractions.dll`
   - `Microsoft.Extensions.DependencyInjection.Abstractions.dll`
   - `Microsoft.Extensions.Configuration.Abstractions.dll`
   - `Microsoft.Extensions.Logging.Abstractions.dll`
   - `Microsoft.Extensions.Primitives.dll`
2. **第三方依赖完全隔离**：插件中引用的 `Refit`（含源生成器接口）、`Newtonsoft.Json`、不同版本驱动库以及 `runtimes/<rid>/native/` 原生库，全部隔离在插件专属 `PluginLoadContext` 中加载，与宿主及其他插件互不冲突。
3. **`DotRack.Sdk` 自动剥离**：打包时自动从 `dotrack/<tfm>/` 中排除上述 5 个白名单 DLL，同时完整保留其余依赖与 `.deps.json`。

## 5. 本地开发调试（`plugin link` / `unlink`）

构建插件时，`DotRack.Sdk` 会在每个 TFM 的输出目录自动生成本地 `dotrack-plugin.json`，可直接直连宿主调试而无需每次打包：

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

## 6. 自动打包与静态扫描错误码（`DotRack.Sdk`）

执行 `dotnet pack -c Release` 时，`DotRack.Sdk` 会使用 `System.Reflection.MetadataLoadContext` **只读静态扫描**（绝不执行插件代码），自动生成包根 `dotrack-plugin.json`、`<packageType name="DotRackPlugin" />`、`dotrack/<tfm>/` 双目标载荷与确定性 SHA-256 校验和（零 `NU5100`/`NU5128` 警告）：

```bash
dotnet pack ./Acme.EchoPlugin/Acme.EchoPlugin.csproj -c Release -o ./artifacts
```

静态扫描错误码对照：

| 错误码 | 含义 | 修复方式 |
| --- | --- | --- |
| `DOTRACK001` | 插件误引用了宿主内部程序集（`DotRack.Core`/`Plugins`/`Host`） | 移除内部包引用，仅保留 `DotRack.Sdk` / `DotRack.Abstractions` |
| `DOTRACK002` | 未找到公开非抽象 `IDotRackPlugin` 入口类 | 添加实现 `IDotRackPlugin` 的 `public` 非抽象类 |
| `DOTRACK003` | 程序集包含多个 `IDotRackPlugin` 入口类 | 合并为唯一插件入口类 |
| `DOTRACK004` | 顶层 `[Command]` 命令名或别名冲突（或与宿主保留命令冲突） | 修改重名命令或别名 |

## 7. 双目标发布与版本兼容建议

- 推荐在 `.csproj` 中保持 `<TargetFrameworks>net8.0;net10.0</TargetFrameworks>`，确保 `.NET 8` 与 `.NET 10` 宿主均能命中原生目标；
- 仅面向 `net8.0` 的插件也可在 `net10.0` 宿主上自动回退运行；仅面向 `net10.0` 的插件在 `net8.0` 宿主安装或加载时会被明确拦截并提示需 `.NET 10` 运行时；
- 参考完整最小示例：[samples/MinimalPlugin](../samples/MinimalPlugin/README.md)。
