English | [简体中文](../../zh-CN/plugins/开发你的插件.md)

# Building Your Own Plugin

A Dotrack plugin is a standard .NET class library referencing `Dotrack.Sdk`. Once packed, the resulting `.nupkg` can be distributed and installed directly via `dotrack plugin install`.

**Prerequisites**: .NET 10 SDK (or .NET 8 SDK) and `dotrack`.

## Create Your First Plugin in 4 Steps

### 1. Scaffold a Plugin Project

```bash
dotrack plugin init Acme.HelloPlugin --command hello
```

This creates a dual-target (`net8.0` and `net10.0`) plugin project in `./Acme.HelloPlugin`, registering the `dotrack hello` top-level command by default.

Common options:

- `--dir <path>`: Custom output directory (defaults to `./<name>`)
- `--command <name>`: Top-level command name (cannot reuse built-in reserved commands: `version`, `config`, `source`, `plugin`, `doctor`, `completion`, `help`)
- `--force`: Overwrite existing files in the target directory

### 2. Implement Your Command Logic

Open the generated command class and add arguments and options as needed:

- Annotate the class with `[Command("hello", Description = "...")]` to define its name and help text.
- Use `[Argument(0, "name", Required = true)]` for positional arguments.
- Use `[Option("-u|--uppercase", Description = "...")]` for command-line options.
- Write results and errors through `context.Output` in `ExecuteAsync` (automatically adapts to `--output text|json`).

### 3. Build & Link Locally for Fast Iteration

```bash
cd Acme.HelloPlugin
dotnet build

# On .NET 10, link the net10.0 output directory (if only .NET 8 SDK is installed, use ./bin/Debug/net8.0)
dotrack plugin link ./bin/Debug/net10.0
```

`Dotrack.Sdk` automatically generates `dotrack-plugin.json` in the output directory during `dotnet build`. Verify the command is registered:

```bash
dotrack plugin list
dotrack hello --help
```

After editing code, run `dotnet build` and invoke `dotrack hello` again to see your changes immediately. When finished, unlink with `dotrack plugin unlink Acme.HelloPlugin`.

### 4. Pack & Distribute

```bash
dotnet pack -c Release -o ./artifacts
```

During build and pack, `Dotrack.Sdk` automatically emits the plugin manifest, gathers dependencies, and validates metadata and command definitions (for example, catching reserved command name collisions). You can distribute the resulting `.nupkg` by:

- Sharing it directly for offline installation via `dotrack plugin install ./Acme.HelloPlugin.0.1.0.nupkg`; or
- Publishing it to a local directory feed or a public/private NuGet feed (such as `nuget.org`, GitHub Packages, or Nexus) so users can install it with `dotrack plugin install Acme.HelloPlugin`.

## Further Reading

For multi-level subcommands, dependency injection, layered configuration, scoped secret storage (`ISecretStore`), raw binary streams (`ICommandStreams`), and custom white-label hosts, see the [Plugin Development Guide](../../../plugin-development.md) and the [samples](../../../../samples/README.md) in the [leoninew/dotrack](https://github.com/leoninew/dotrack) repository.

---

Previous: [Plugin Sources & Authentication](sources-and-auth.md) | [Back to Overview](../../README.md)
