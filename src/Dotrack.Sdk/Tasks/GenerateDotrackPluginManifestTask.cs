using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Build.Framework;

namespace Dotrack.Sdk.Tasks;

/// <summary>
/// Read-only MSBuild task using <see cref="MetadataLoadContext"/> to validate plugin contracts
/// without executing any plugin code, and emit a per-TFM local <c>dotrack-plugin.json</c> for <c>plugin link</c>.
/// </summary>
public sealed class GenerateDotrackPluginManifestTask : Microsoft.Build.Utilities.Task
{
    private const string PluginInterfaceFullName = "Dotrack.Abstractions.Plugins.IDotrackPlugin";
    private const string PluginMetadataAttributeFullName = "Dotrack.Abstractions.Plugins.PluginMetadataAttribute";
    private const string CommandAttributeFullName = "Dotrack.Abstractions.Commands.CommandAttribute";
    private const string ParentCommandAttributeFullName = "Dotrack.Abstractions.Commands.ParentCommandAttribute";
    private const string GenericCommandBasePrefix = "Dotrack.Abstractions.Commands.CommandBase`1";

    /// <summary>Gets or sets the full path to the compiled plugin assembly.</summary>
    [Required]
    public string AssemblyPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the full path to the plugin <c>.deps.json</c> file.</summary>
    [Required]
    public string DepsFilePath { get; set; } = string.Empty;

    /// <summary>Gets or sets the build output directory for this target framework.</summary>
    [Required]
    public string OutputDirectory { get; set; } = string.Empty;

    /// <summary>Gets or sets the target framework moniker (for example, <c>net8.0</c> or <c>net10.0</c>).</summary>
    [Required]
    public string TargetFramework { get; set; } = string.Empty;

    /// <summary>Gets or sets the NuGet package identifier.</summary>
    [Required]
    public string PluginId { get; set; } = string.Empty;

    /// <summary>Gets or sets the plugin semantic version string.</summary>
    [Required]
    public string PluginVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the default display name.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Gets or sets the default description.</summary>
    public string? Description { get; set; }

    /// <summary>Gets or sets the semicolon- or comma-delimited authors string.</summary>
    public string? Authors { get; set; }

    /// <summary>Gets or sets the default host API version string.</summary>
    public string HostApiVersion { get; set; } = "0.2";

    /// <summary>Gets or sets the default minimum host semantic version.</summary>
    public string? MinHostVersion { get; set; }

    /// <summary>Gets or sets the MSBuild compile reference paths used to resolve metadata cleanly.</summary>
    public ITaskItem[] ReferencePaths { get; set; } = [];

    /// <summary>Gets or sets the output path where local <c>dotrack-plugin.json</c> is written.</summary>
    [Required]
    public string OutputManifestPath { get; set; } = string.Empty;

    /// <inheritdoc />
    public override bool Execute()
    {
        if (!File.Exists(AssemblyPath))
        {
            Log.LogError("DOTRACK000", null, null, null, 0, 0, 0, 0, "Plugin assembly '{0}' does not exist.", AssemblyPath);
            return false;
        }

        if (!File.Exists(DepsFilePath))
        {
            Log.LogError(
                "DOTRACK005",
                null,
                null,
                null,
                0,
                0,
                0,
                0,
                "Plugin dependency file '{0}' was not generated. Ensure EnableDynamicLoading is true.",
                DepsFilePath);
            return false;
        }

        try
        {
            var resolverPaths = BuildMetadataResolverPaths();
            var coreAssemblyName = FindCoreAssemblyName(resolverPaths);
            var resolver = new PathAssemblyResolver(resolverPaths);

            string entryTypeName;
            List<SdkPluginCommandEntry> commands;
            MetadataOverride? metadataOverride;

            using (var mlc = new MetadataLoadContext(resolver, coreAssemblyName))
            {
                var assembly = mlc.LoadFromAssemblyPath(AssemblyPath);

                // 1. Reject forbidden references to host internal assemblies.
                if (!ValidateNoForbiddenHostReferences(assembly))
                {
                    return false;
                }

                // 2. Require exactly one public non-abstract IDotrackPlugin implementation.
                if (!TryFindSinglePluginEntry(assembly, out var entryType) || entryType is null)
                {
                    return false;
                }

                entryTypeName = entryType.FullName ?? entryType.Name;

                // 3. Extract optional [PluginMetadata] from assembly or entry type.
                metadataOverride = ExtractPluginMetadata(assembly, entryType);

                // 4. Scan top-level [Command] types and detect name/alias collisions.
                if (!TryScanTopLevelCommands(assembly, out commands))
                {
                    return false;
                }
            }

            var effectiveId = FirstNonEmpty(metadataOverride?.Id, PluginId) ?? PluginId;
            var effectiveDisplayName = FirstNonEmpty(metadataOverride?.DisplayName, DisplayName, effectiveId);
            var effectiveDescription = FirstNonEmpty(metadataOverride?.Description, Description);
            var effectiveHostApi = FirstNonEmpty(metadataOverride?.HostApiVersion, HostApiVersion) ?? "0.2";
            var effectiveMinHost = FirstNonEmpty(metadataOverride?.MinHostVersion, MinHostVersion);
            var effectiveAuthors = metadataOverride?.Authors is { Count: > 0 }
                ? metadataOverride.Authors
                : ParseAuthors(Authors);

            var assemblyFileName = Path.GetFileName(AssemblyPath);
            var depsFileName = Path.GetFileName(DepsFilePath);
            var assemblySha256 = SdkManifestHelpers.ComputeFileSha256(AssemblyPath);

            var localFileHashes = new List<(string RelativePath, string FileSha256)>();
            foreach (var file in Directory.EnumerateFiles(OutputDirectory, "*", SearchOption.AllDirectories))
            {
                var relative = SdkManifestHelpers.NormalizeRelativePath(Path.GetRelativePath(OutputDirectory, file));
                if (string.Equals(relative, SdkManifestHelpers.ManifestFileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var fileName = Path.GetFileName(file);
                if (!relative.Contains('/', StringComparison.Ordinal) &&
                    SdkManifestHelpers.SharedWhitelistDlls.Contains(fileName))
                {
                    continue;
                }

                localFileHashes.Add((relative, SdkManifestHelpers.ComputeFileSha256(file)));
            }

            var manifest = new SdkPluginManifest
            {
                SchemaVersion = 1,
                Id = effectiveId,
                Version = PluginVersion.Trim(),
                DisplayName = effectiveDisplayName,
                Description = effectiveDescription,
                Authors = effectiveAuthors,
                HostApiVersion = effectiveHostApi,
                MinHostVersion = effectiveMinHost,
                Targets = new Dictionary<string, SdkPluginTargetEntry>(StringComparer.OrdinalIgnoreCase)
                {
                    [TargetFramework.Trim()] = new SdkPluginTargetEntry
                    {
                        Assembly = assemblyFileName,
                        DepsFile = depsFileName,
                        EntryType = entryTypeName,
                        Sha256 = assemblySha256,
                    },
                },
                Commands = commands,
                Checksum = new SdkPluginChecksum
                {
                    Algorithm = "SHA256",
                    FilesHash = SdkManifestHelpers.ComputeFilesHash(localFileHashes),
                },
            };

            var manifestDir = Path.GetDirectoryName(OutputManifestPath);
            if (!string.IsNullOrEmpty(manifestDir))
            {
                Directory.CreateDirectory(manifestDir);
            }

            var json = JsonSerializer.Serialize(manifest, SdkManifestHelpers.JsonOptions) + "\n";
            File.WriteAllText(OutputManifestPath, json, SdkManifestHelpers.Utf8NoBom);

            Log.LogMessage(
                MessageImportance.Low,
                "Generated local Dotrack plugin manifest '{0}' (entry='{1}', commands={2}).",
                OutputManifestPath,
                entryTypeName,
                commands.Count);
            return true;
        }
        catch (Exception ex)
        {
            Log.LogErrorFromException(ex, showStackTrace: true);
            return false;
        }
    }

    private List<string> BuildMetadataResolverPaths()
    {
        var bySimpleName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void TryAddFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return;
            }

            var name = Path.GetFileNameWithoutExtension(path);
            if (!string.IsNullOrEmpty(name) && !bySimpleName.ContainsKey(name))
            {
                bySimpleName[name] = Path.GetFullPath(path);
            }
        }

        // Priority 1: Target assembly itself
        TryAddFile(AssemblyPath);

        // Priority 2: Compile reference paths (match target TFM accurately even across net8.0/net10.0)
        foreach (var item in ReferencePaths)
        {
            TryAddFile(item.ItemSpec);
        }

        // Priority 3: Build output directory assemblies
        if (Directory.Exists(OutputDirectory))
        {
            foreach (var dll in Directory.EnumerateFiles(OutputDirectory, "*.dll", SearchOption.TopDirectoryOnly))
            {
                TryAddFile(dll);
            }
        }

        // Priority 4: Current runtime BCL fallback
        var runtimeDir = RuntimeEnvironment.GetRuntimeDirectory();
        if (Directory.Exists(runtimeDir))
        {
            foreach (var dll in Directory.EnumerateFiles(runtimeDir, "*.dll", SearchOption.TopDirectoryOnly))
            {
                TryAddFile(dll);
            }
        }

        return [.. bySimpleName.Values];
    }

    private static string FindCoreAssemblyName(List<string> paths)
    {
        foreach (var path in paths)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (string.Equals(name, "System.Private.CoreLib", StringComparison.OrdinalIgnoreCase))
            {
                return "System.Private.CoreLib";
            }
        }

        return "System.Runtime";
    }

    private bool ValidateNoForbiddenHostReferences(Assembly assembly)
    {
        var valid = true;
        foreach (var reference in assembly.GetReferencedAssemblies())
        {
            var name = reference.Name;
            if (!string.IsNullOrEmpty(name) && SdkManifestHelpers.ForbiddenHostInternalAssemblies.Contains(name))
            {
                Log.LogError(
                    "DOTRACK001",
                    null,
                    null,
                    null,
                    0,
                    0,
                    0,
                    0,
                    "Dotrack plugin '{0}' must not reference host internal assembly '{1}'. Reference only Dotrack.Sdk / Dotrack.Abstractions.",
                    PluginId,
                    name);
                valid = false;
            }
        }

        return valid;
    }

    private bool TryFindSinglePluginEntry(Assembly assembly, out Type? entryType)
    {
        var candidates = new List<Type>();
        foreach (var type in GetLoadableTypes(assembly))
        {
            if (!type.IsPublic || type.IsAbstract || type.IsInterface || type.IsGenericTypeDefinition)
            {
                continue;
            }

            if (ImplementsInterface(type, PluginInterfaceFullName))
            {
                candidates.Add(type);
            }
        }

        if (candidates.Count == 0)
        {
            Log.LogError(
                "DOTRACK002",
                null,
                null,
                null,
                0,
                0,
                0,
                0,
                "Dotrack plugin '{0}' must declare exactly one public non-abstract class implementing '{1}', but none was found.",
                PluginId,
                PluginInterfaceFullName);
            entryType = null;
            return false;
        }

        if (candidates.Count > 1)
        {
            var names = string.Join(", ", candidates.Select(static c => c.FullName ?? c.Name));
            Log.LogError(
                "DOTRACK003",
                null,
                null,
                null,
                0,
                0,
                0,
                0,
                "Dotrack plugin '{0}' must declare exactly one public non-abstract class implementing '{1}', but found {2}: {3}.",
                PluginId,
                PluginInterfaceFullName,
                candidates.Count,
                names);
            entryType = null;
            return false;
        }

        entryType = candidates[0];
        return true;
    }

    private bool TryScanTopLevelCommands(Assembly assembly, out List<SdkPluginCommandEntry> commands)
    {
        commands = [];
        var seenTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var valid = true;

        var types = GetLoadableTypes(assembly)
            .OrderBy(static t => t.FullName, StringComparer.Ordinal);

        foreach (var type in types)
        {
            if (!type.IsPublic || type.IsAbstract || type.IsInterface || type.IsGenericTypeDefinition)
            {
                continue;
            }

            var commandAttr = FindCustomAttribute(type.GetCustomAttributesData(), CommandAttributeFullName);
            if (commandAttr is null)
            {
                continue;
            }

            // Skip subcommands (declared via [ParentCommand] or CommandBase<TParent>).
            if (IsSubCommand(type))
            {
                continue;
            }

            var commandName = GetConstructorStringArg(commandAttr, 0)?.Trim();
            if (string.IsNullOrWhiteSpace(commandName))
            {
                Log.LogError(
                    "DOTRACK004",
                    null,
                    null,
                    null,
                    0,
                    0,
                    0,
                    0,
                    "Top-level command type '{0}' has an empty [Command] name.",
                    type.FullName ?? type.Name);
                valid = false;
                continue;
            }

            var aliases = GetNamedStringArrayArg(commandAttr, "Aliases");
            var description = GetNamedStringArg(commandAttr, "Description");

            if (!seenTokens.Add(commandName))
            {
                Log.LogError(
                    "DOTRACK004",
                    null,
                    null,
                    null,
                    0,
                    0,
                    0,
                    0,
                    "Duplicate top-level command name or alias '{0}' declared on '{1}'.",
                    commandName,
                    type.FullName ?? type.Name);
                valid = false;
            }

            var distinctAliases = new List<string>();
            foreach (var alias in aliases)
            {
                var trimmed = alias.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                if (!seenTokens.Add(trimmed))
                {
                    Log.LogError(
                        "DOTRACK004",
                        null,
                        null,
                        null,
                        0,
                        0,
                        0,
                        0,
                        "Duplicate top-level command alias '{0}' declared on '{1}'.",
                        trimmed,
                        type.FullName ?? type.Name);
                    valid = false;
                }
                else
                {
                    distinctAliases.Add(trimmed);
                }
            }

            commands.Add(new SdkPluginCommandEntry
            {
                Name = commandName,
                Aliases = distinctAliases,
                Description = description,
            });
        }

        commands = commands.OrderBy(static c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return valid;
    }

    private static bool IsSubCommand(Type type)
    {
        if (FindCustomAttribute(type.GetCustomAttributesData(), ParentCommandAttributeFullName) is not null)
        {
            return true;
        }

        var current = type.BaseType;
        while (current is not null)
        {
            var fullName = current.FullName;
            if (!string.IsNullOrEmpty(fullName) &&
                fullName.StartsWith(GenericCommandBasePrefix, StringComparison.Ordinal))
            {
                return true;
            }

            current = current.BaseType;
        }

        return false;
    }

    private static MetadataOverride? ExtractPluginMetadata(Assembly assembly, Type entryType)
    {
        var attr = FindCustomAttribute(entryType.GetCustomAttributesData(), PluginMetadataAttributeFullName)
            ?? FindCustomAttribute(assembly.GetCustomAttributesData(), PluginMetadataAttributeFullName);

        if (attr is null)
        {
            return null;
        }

        var ctorId = GetConstructorStringArg(attr, 0);
        var propId = GetNamedStringArg(attr, "Id");
        var displayName = GetNamedStringArg(attr, "DisplayName");
        var description = GetNamedStringArg(attr, "Description");
        var hostApiVersion = GetNamedStringArg(attr, "HostApiVersion");
        var minHostVersion = GetNamedStringArg(attr, "MinHostVersion");
        var authors = GetNamedStringArrayArg(attr, "Authors");

        return new MetadataOverride(
            FirstNonEmpty(propId, ctorId),
            displayName,
            description,
            hostApiVersion,
            minHostVersion,
            authors);
    }

    private static bool ImplementsInterface(Type type, string interfaceFullName)
    {
        foreach (var iface in type.GetInterfaces())
        {
            if (string.Equals(iface.FullName, interfaceFullName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(static t => t is not null)!;
        }
    }

    private static CustomAttributeData? FindCustomAttribute(
        IList<CustomAttributeData> attributes,
        string fullName)
    {
        foreach (var attr in attributes)
        {
            if (string.Equals(attr.AttributeType.FullName, fullName, StringComparison.Ordinal))
            {
                return attr;
            }
        }

        return null;
    }

    private static string? GetConstructorStringArg(CustomAttributeData attr, int index)
    {
        if (attr.ConstructorArguments.Count <= index)
        {
            return null;
        }

        return attr.ConstructorArguments[index].Value as string;
    }

    private static string? GetNamedStringArg(CustomAttributeData attr, string name)
    {
        foreach (var named in attr.NamedArguments)
        {
            if (string.Equals(named.MemberName, name, StringComparison.Ordinal))
            {
                return named.TypedValue.Value as string;
            }
        }

        return null;
    }

    private static List<string> GetNamedStringArrayArg(CustomAttributeData attr, string name)
    {
        foreach (var named in attr.NamedArguments)
        {
            if (string.Equals(named.MemberName, name, StringComparison.Ordinal) &&
                named.TypedValue.Value is IReadOnlyCollection<CustomAttributeTypedArgument> elements)
            {
                var values = new List<string>(elements.Count);
                foreach (var element in elements)
                {
                    if (element.Value is string str && !string.IsNullOrWhiteSpace(str))
                    {
                        values.Add(str.Trim());
                    }
                }

                return values;
            }
        }

        return [];
    }

    private static List<string> ParseAuthors(string? rawAuthors)
    {
        if (string.IsNullOrWhiteSpace(rawAuthors))
        {
            return [];
        }

        return rawAuthors
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static a => a.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static string? FirstNonEmpty(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return null;
    }

    private sealed record MetadataOverride(
        string? Id,
        string? DisplayName,
        string? Description,
        string? HostApiVersion,
        string? MinHostVersion,
        List<string> Authors);
}
