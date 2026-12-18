using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Dotrack.Plugins.Installation;
using Dotrack.Plugins.Registry;

namespace Dotrack.Plugins.Scaffolding;

/// <summary>
/// Options controlling generation of a dual-target (<c>net8.0;net10.0</c>) Dotrack plugin project.
/// </summary>
public sealed class PluginScaffoldOptions
{
    /// <summary>
    /// Default <c>Dotrack.Sdk</c> package version written into scaffolded projects,
    /// resolved dynamically from the current <c>Dotrack.Plugins</c> assembly version.
    /// </summary>
    public static string DefaultSdkVersion { get; } = ResolveDefaultSdkVersion();

    private static string ResolveDefaultSdkVersion()
    {
        var assembly = typeof(PluginScaffoldOptions).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plusIndex = informational.IndexOf('+', StringComparison.Ordinal);
            return plusIndex > 0 ? informational[..plusIndex] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.2";
    }

    /// <summary>Gets or sets the plugin project and package identifier (for example, <c>Acme.HelloPlugin</c>).</summary>
    public required string Name { get; init; }

    /// <summary>Gets or sets the target project directory (defaults to <c>./&lt;Name&gt;</c>).</summary>
    public string? OutputDirectory { get; init; }

    /// <summary>Gets or sets the optional top-level CLI command name (auto-derived if omitted).</summary>
    public string? CommandName { get; init; }

    /// <summary>Gets or sets the <c>Dotrack.Sdk</c> package version.</summary>
    public string SdkVersion { get; init; } = DefaultSdkVersion;

    /// <summary>Gets or sets a value indicating whether existing files may be overwritten.</summary>
    public bool Force { get; init; }
}

/// <summary>
/// Outcome returned by <see cref="PluginScaffolder.Scaffold"/>.
/// </summary>
public sealed record PluginScaffoldResult(
    string ProjectName,
    string ProjectDirectory,
    string CommandName,
    string SdkVersion,
    IReadOnlyList<string> GeneratedFiles);

/// <summary>
/// Generates a ready-to-build, ready-to-pack dual-target (<c>net8.0;net10.0</c>) Dotrack plugin project
/// adhering to all Dotrack SDK and contract rules (zero premature <c>BuildServiceProvider</c>, <c>text|json</c> output,
/// and <c>CancellationToken</c> propagation).
/// </summary>
public sealed partial class PluginScaffolder
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Scaffolds a new Dotrack plugin project on disk.
    /// </summary>
    public PluginScaffoldResult Scaffold(PluginScaffoldOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var projectName = options.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(projectName) ||
            projectName.Contains("..", StringComparison.Ordinal) ||
            !ProjectNameRegex().IsMatch(projectName))
        {
            throw new PluginOperationException(
                $"Invalid plugin name '{options.Name}'. Use a valid package identifier (letters, digits, '.', '_', '-').",
                projectName);
        }

        var sdkVersion = string.IsNullOrWhiteSpace(options.SdkVersion)
            ? PluginScaffoldOptions.DefaultSdkVersion
            : options.SdkVersion.Trim();

        var commandName = string.IsNullOrWhiteSpace(options.CommandName)
            ? DeriveDefaultCommandName(projectName)
            : options.CommandName.Trim().ToLowerInvariant();

        if (!CommandNameRegex().IsMatch(commandName))
        {
            throw new PluginOperationException(
                $"Invalid command name '{commandName}'. Use lowercase letters, digits, and hyphens starting with a letter.",
                projectName);
        }

        if (ReservedHostCommands.IsReserved(commandName))
        {
            throw new PluginOperationException(
                $"Command name '{commandName}' is reserved by the Dotrack host. Choose a different name via '--command'.",
                projectName);
        }

        var targetDir = string.IsNullOrWhiteSpace(options.OutputDirectory)
            ? Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), projectName))
            : Path.GetFullPath(options.OutputDirectory.Trim());

        var namespaceName = BuildValidNamespace(projectName);
        var classPrefix = BuildClassPrefix(projectName);

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{projectName}.csproj"] = RenderCsproj(projectName, sdkVersion),
            [$"{classPrefix}Plugin.cs"] = RenderPluginEntry(namespaceName, projectName, classPrefix, commandName),
            [$"{classPrefix}Command.cs"] = RenderCommand(namespaceName, classPrefix, commandName),
            ["README.md"] = RenderReadme(projectName, commandName),
        };

        if (!options.Force && Directory.Exists(targetDir))
        {
            var collisions = files.Keys
                .Where(f => File.Exists(Path.Combine(targetDir, f)))
                .ToArray();
            if (collisions.Length > 0)
            {
                throw new PluginOperationException(
                    $"Target directory '{targetDir}' already contains existing file(s): {string.Join(", ", collisions)}. Re-run with '--force' to overwrite.",
                    projectName);
            }
        }

        Directory.CreateDirectory(targetDir);
        var generatedPaths = new List<string>(files.Count);
        foreach (var (fileName, content) in files)
        {
            var fullPath = Path.Combine(targetDir, fileName);
            File.WriteAllText(fullPath, content.Replace("\r\n", "\n", StringComparison.Ordinal), Utf8NoBom);
            generatedPaths.Add(fullPath);
        }

        return new PluginScaffoldResult(projectName, targetDir, commandName, sdkVersion, generatedPaths);
    }

    internal static string DeriveDefaultCommandName(string projectName)
    {
        var lastSegment = projectName.Split('.', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? projectName;
        if (lastSegment.Length > 6 && lastSegment.EndsWith("Plugin", StringComparison.OrdinalIgnoreCase))
        {
            lastSegment = lastSegment[..^6];
        }

        var sb = new StringBuilder();
        for (var i = 0; i < lastSegment.Length; i++)
        {
            var c = lastSegment[i];
            if (!char.IsLetterOrDigit(c))
            {
                if (sb.Length > 0 && sb[^1] != '-')
                {
                    sb.Append('-');
                }

                continue;
            }

            if (char.IsUpper(c) && sb.Length > 0 && sb[^1] != '-' && char.IsLower(lastSegment[i - 1]))
            {
                sb.Append('-');
            }

            sb.Append(char.ToLowerInvariant(c));
        }

        var derived = sb.ToString().Trim('-');
        if (string.IsNullOrEmpty(derived) || !char.IsLetter(derived[0]) || ReservedHostCommands.IsReserved(derived))
        {
            derived = "sample-cmd";
        }

        return derived;
    }

    private static string BuildValidNamespace(string projectName)
    {
        var segments = projectName.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var cleaned = new List<string>(segments.Length);
        foreach (var seg in segments)
        {
            var sb = new StringBuilder();
            foreach (var c in seg)
            {
                sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
            }

            var part = sb.ToString();
            if (part.Length == 0 || char.IsDigit(part[0]))
            {
                part = $"P{part}";
            }

            cleaned.Add(part);
        }

        return string.Join('.', cleaned);
    }

    private static string BuildClassPrefix(string projectName)
    {
        var lastSegment = projectName.Split('.', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? projectName;
        var words = Regex.Split(lastSegment, "[^A-Za-z0-9]+").Where(static w => w.Length > 0).ToArray();
        var sb = new StringBuilder();
        foreach (var word in words)
        {
            sb.Append(char.ToUpperInvariant(word[0]));
            if (word.Length > 1)
            {
                sb.Append(word[1..]);
            }
        }

        var prefix = sb.ToString();
        if (prefix.Length > 6 && prefix.EndsWith("Plugin", StringComparison.OrdinalIgnoreCase))
        {
            prefix = prefix[..^6];
        }

        if (string.IsNullOrEmpty(prefix) || !char.IsLetter(prefix[0]))
        {
            prefix = "Sample";
        }

        return prefix;
    }

    private static string RenderCsproj(string projectName, string sdkVersion)
    {
        return $$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net8.0;net10.0</TargetFrameworks>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
                <PackageId>{{projectName}}</PackageId>
                <Version>0.1.0</Version>
                <Description>Dotrack plugin '{{projectName}}'.</Description>
                <PackageReadmeFile>README.md</PackageReadmeFile>
                <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
              </PropertyGroup>

              <ItemGroup>
                <PackageReference Include="Dotrack.Sdk" Version="{{sdkVersion}}" />
              </ItemGroup>

              <ItemGroup>
                <None Include="README.md" Pack="true" PackagePath="\" />
              </ItemGroup>
            </Project>
            """;
    }

    private static string RenderPluginEntry(
        string namespaceName,
        string projectName,
        string classPrefix,
        string commandName)
    {
        return $$"""
            using Dotrack.Abstractions.Plugins;
            using Microsoft.Extensions.DependencyInjection;

            namespace {{namespaceName}};

            /// <summary>
            /// Entry point for the <c>{{projectName}}</c> Dotrack plugin.
            /// </summary>
            [PluginMetadata("{{projectName}}", DisplayName = "{{classPrefix}} Plugin", Description = "Exposes the '{{commandName}}' command.")]
            public sealed class {{classPrefix}}Plugin : IDotrackPlugin
            {
                /// <inheritdoc />
                public void Configure(IPluginBuilder builder)
                {
                    ArgumentNullException.ThrowIfNull(builder);

                    // Register plugin services and commands without ever calling BuildServiceProvider().
                    builder.Services.AddSingleton<{{classPrefix}}Service>();
                    builder.AddCommand<{{classPrefix}}Command>();
                }
            }

            /// <summary>
            /// Sample dependency-injected service used by <see cref="{{classPrefix}}Command"/>.
            /// </summary>
            public sealed class {{classPrefix}}Service
            {
                /// <summary>Formats a greeting message.</summary>
                public string FormatMessage(string greeting, string target) => $"{greeting}, {target}!";
            }
            """;
    }

    private static string RenderCommand(
        string namespaceName,
        string classPrefix,
        string commandName)
    {
        return $$"""
            using Dotrack.Abstractions.Commands;
            using Dotrack.Abstractions.Output;

            namespace {{namespaceName}};

            /// <summary>
            /// Top-level <c>{{commandName}}</c> command exposed by this Dotrack plugin.
            /// </summary>
            [Command("{{commandName}}", Description = "Run the {{commandName}} plugin command.")]
            public sealed class {{classPrefix}}Command({{classPrefix}}Service service) : CommandBase
            {
                /// <summary>Gets or sets the target name.</summary>
                [Argument(0, "name", Description = "Target name (default: World).", Required = false)]
                public string Name { get; set; } = "World";

                /// <summary>Gets or sets an optional custom greeting prefix.</summary>
                [Option("--greeting", Description = "Custom greeting prefix (overrides config).")]
                public string? Greeting { get; set; }

                /// <inheritdoc />
                public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
                {
                    ArgumentNullException.ThrowIfNull(context);
                    cancellationToken.ThrowIfCancellationRequested();

                    var effectiveGreeting = !string.IsNullOrWhiteSpace(Greeting)
                        ? Greeting.Trim()
                        : context.Configuration["{{commandName}}:greeting"] ?? "Hello";

                    var message = service.FormatMessage(effectiveGreeting, Name);

                    if (context.Format == OutputFormat.Json)
                    {
                        context.Output.WriteJson(new
                        {
                            Command = "{{commandName}}",
                            Message = message,
                            Target = Name,
                        });
                        return Task.FromResult(ExitCodes.Success);
                    }

                    context.Output.WriteResultLine(message);
                    return Task.FromResult(ExitCodes.Success);
                }
            }
            """;
    }

    private static string RenderReadme(string projectName, string commandName)
    {
        return $$"""
            # {{projectName}}

            Dual-target (`net8.0;net10.0`) Dotrack plugin generated by `dotrack plugin init`.

            ## Build and Pack

            ```bash
            dotnet build -c Release
            dotnet pack -c Release -o ./artifacts
            ```

            ## Local Development Link

            ```bash
            dotrack plugin link ./bin/Release/net10.0
            dotrack {{commandName}} Dotrack --output json
            dotrack plugin unlink {{projectName}}
            ```

            ## Install Packed Package

            ```bash
            dotrack plugin install ./artifacts/{{projectName}}.0.1.0.nupkg
            dotrack {{commandName}} Dotrack
            ```
            """;
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9._-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectNameRegex();

    [GeneratedRegex("^[a-z][a-z0-9-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CommandNameRegex();
}
