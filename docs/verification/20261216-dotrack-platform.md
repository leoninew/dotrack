# Verification / 验证：dotrack-platform

最后修改时间: 2026-12-16 11:05:00

## Review status / 审查状态

Accepted（M1 基线已验收；M2–M4 待后续补充）

## Scope and integration / 范围与集成

- **当前验证阶段**：**里程碑 M1（契约、命令引擎与宿主骨架）整体验收**（覆盖意图 `docs/intent/20261216-dotrack-platform.md` 验收编号 `A01`–`A05`；M2–M4 对应 `A06`–`A13` 尚未进入实施）。
- **基线与变更范围**：代码工作区 `<workspace>/dotrack`（分支 `develop`，基线提交 `c0f28a9`，全部改动暂保留在工作区待用户授权后提交）。
- **子任务交付与集成核对（M1）**：
  - `T01`（频道 `#3`，分配 `A01-01`，执行者 `开发`）：修正 `global.json`（`10.0.0` → `10.0.100`），建立双目标 5 核心项目 + 4 测试项目骨架并纳入 `DotRack.sln`，完成 `DotRack.Abstractions` 18 份纯契约与 57 项双目标契约纯度测试 → **已审查 diff 并独立复测接受（`done`）**。
  - `T02`（频道 `#5`，分配 `A02-01`，执行者 `开发`）：完成 `DotRack.Core` 命令引擎与 `System.CommandLine` `2.0.16` 内部封装；主责审查后顺手修平 2 处边界（`Stage0ArgumentParser` 缺值不吞后续已知宿主开关 `--no-plugin`/`--help`、`--version --help` 优先帮助并补回归用例） → **已审查 diff 并独立复测接受（`done`）**。
  - `T03`（频道 `#7`，分配 `A03-01`，执行者 `开发`）：完成 `IHostPaths`（Windows/macOS/Linux XDG + `DOTRACK_HOME`）、5 层多 Profile 分层配置与原子文件存储、可复用白标 `DotRackHostBuilder`、`StderrLoggerProvider` 日志隔离与内置 `version` / `config`（6 子命令） → **已审查 diff 并独立复测接受（`done`）**。
  - `T04`（频道 `#8`，分配 `A04-01`，执行者 `开发`）：完成 `DotRack.Plugins` M1 扩展点接口/空实现（保持零反向依赖 `DotRack.Core`）、`DotRack.Sdk` M1 打包骨架（含 `build/_._` 消 `NU5128`）、`DotRack.Host` 极薄入口与 `SignalCancellationBridge`、双目标真实子进程 E2E 测试 → **已审查 diff 并独立复测接受（`done`）**。

## Acceptance results / 验收结果

| 验收 ID | 阶段 | 结果 | 证据或未满足原因 |
| --- | --- | --- | --- |
| A01 | M1 | **通过** | `global.json` 修正为 `10.0.100`；9 项目 × `net8.0`/`net10.0` 在 `Release` 与 `Debug` 均 0 Warning / 0 Error；5 非测试包 `dotnet pack` 零警告产出。 |
| A02 | M1 | **通过** | `DotRack.Abstractions.Tests`（`net8.0` 57/57、`net10.0` 57/57）反射断言 `DotRack.Abstractions` 零引用 `System.CommandLine`/`NuGet.*`/宿主内部程序集，非 BCL 引用严格限于 `8.0.x` 共享抽象下界。 |
| A03 | M1 | **通过** | `DotRack.Core.Tests`（`net8.0` 60/60、`net10.0` 60/60）覆盖强类型绑定、显式 `Order`、重名与大小写选项冲突、`-pv`/`-fv`/`-sv` + `-rq`、`-O`/`-o`、`-H` 防吞尾参、`--output` 局部遮蔽、`DataAnnotations`+`IValidatableObject`、父命令默认帮助、`0/1/2/130` 退出码及 `DotRack.Core` 公开 API 零泄露 `System.CommandLine`。 |
| A04 | M1 | **通过** | `DotRack.Core.Tests` 覆盖 `IHostPaths` 跨 OS 模拟与 `DOTRACK_HOME` 覆写、5 层配置合并与 `--show-source` 溯源、原子 JSON 写入与坏 JSON 报错、单次 `BuildServiceProvider()`、`StderrLoggerProvider` 隔离及内置 `version` / `config` 全套 6 子命令；全仓 `src/` 静态审计零 `Assembly.GetEntryAssembly()` 调用。 |
| A05 | M1 | **通过** | `DotRack.Plugins.Tests`（3/3 × 2）与 `DotRack.Host.Tests`（7/7 × 2）覆盖双目标真实 `dotnet DotRack.Host.dll` 子进程退出码 `0`/`1`/`2`、`--output json --verbose` 管道纯净度、`--no-plugin`/`DOTRACK_NO_PLUGIN=1|true` 探针零调用，以及 `SignalCancellationBridge` 与取消中断退出码 `130`。 |
| A06–A08 | M2 | 未验证 | 计划于 M2（`T05`–`T07`）实施。 |
| A09–A11 | M3 | 未验证 | 计划于 M3（`T08`–`T10`）实施。 |
| A12–A13 | M4 | 未验证 | 计划于 M4（`T11`–`T12`）实施。 |

## Check results / 检查结果

环境：Windows 11 (`win-x64`)，.NET SDK `10.0.405`（另装 `8.0.428`），运行目标 `.NET 8.0.34` 与 `.NET 10.0.16`。

| 命令或检查 | 实际结果 |
| --- | --- |
| `dotnet build DotRack.sln -c Release` | 退出码 `0`；`Build succeeded. 0 Warning(s), 0 Error(s)`（9 项目 × `net8.0`/`net10.0`） |
| `dotnet test DotRack.sln -c Release --no-build` | 退出码 `0`；全绿 254/254（`Abstractions` 57×2、`Core` 60×2、`Plugins` 3×2、`Host` 7×2） |
| `dotnet build DotRack.sln -c Debug` | 退出码 `0`；`Build succeeded. 0 Warning(s), 0 Error(s)` |
| `dotnet test DotRack.sln -c Debug --no-build` | 退出码 `0`；全绿 254/254 |
| `dotnet pack DotRack.sln -c Release --no-build -o <temp>` | 退出码 `0`；0 Warning，产出 `DotRack.{Abstractions,Core,Plugins,Sdk,Host}.0.1.0.nupkg`（临时目录已清理） |
| `git diff --check` | 退出码 `0`；无空白字符错误 |
| `src/**/*.cs` 静态检索 `GetEntryAssembly` | 0 处代码调用（仅 3 处注释说明无耦合） |

## Risks and conclusion / 风险与结论

- **M1 验收结论**：`A01`–`A05` 全部通过，M1 达到可提交与进入 M2 的质量基线。
- **已知局限与后续项**：
  - 本机为 Windows 环境，Linux/macOS 路径与 POSIX 信号分支通过可注入平台抽象和隔离信号桥接单测验证，跨 OS 实机行为建议在 M4 CI（Linux/macOS runner）进一步实跑复核。
  - `dotnet pack` 提示缺包级 `README.md`（信息提示而非警告，不影响 0 Warning 门禁），计划于 M4（`T12`）统一补充包级 README。
  - 当前工作区全部改动尚未提交 Git（保留供用户确认）；建议分 2 个提交或合并提交：
    - `docs: add DotRack architecture design and SpecFlow M1-M4 plan`
    - `feat(m1): scaffold dual-target solution, abstractions, command engine, layered config, and host E2E`
- **待用户决策**：
  1. 是否确认提交当前 M1 工作区改动（以及采用单次提交还是文档/代码拆分提交；不推送远端，除非明确要求）；
  2. 是否授权启动 **M2（`T05`–`T07`：Manifest Schema v1、`DotRack.Sdk` 自动打包、原生 ALC 隔离按需懒加载与本地 `.nupkg`/`link` 闭环）** 并继续由当前 `开发` 成员（`antigravity / gemini-4-neon / high`）推进。
