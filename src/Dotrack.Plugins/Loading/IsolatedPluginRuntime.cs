using System.Reflection;
using Dotrack.Abstractions.Plugins;
using Dotrack.Plugins.Manifest;
using Dotrack.Plugins.Registry;
using Microsoft.Extensions.DependencyInjection;

namespace Dotrack.Plugins.Loading;

/// <summary>
/// Production <see cref="IPluginRuntime"/> implementing Stage 1 zero-load placeholder indexing,
/// Stage 2 on-demand single-plugin activation inside an isolated <see cref="PluginLoadContext"/>,
/// and per-plugin <c>degraded</c> fault isolation without ever calling <c>BuildServiceProvider()</c>.
/// </summary>
public sealed class IsolatedPluginRuntime : IPluginRuntime
{
    private readonly PluginRegistryStore _registryStore;
    private readonly string _hostTargetFramework;
    private readonly string? _bundledPluginsDirectory;
    private readonly Dictionary<string, PluginLoadContext> _loadedContexts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Assembly> _loadedAssemblies = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="IsolatedPluginRuntime"/> class.
    /// </summary>
    /// <param name="registryStore">Optional registry store.</param>
    /// <param name="commandIndex">Optional command index provider.</param>
    /// <param name="hostTargetFramework">Optional host TFM override for cross-TFM testing (defaults to current runtime TFM).</param>
    /// <param name="bundledPluginsDirectory">Optional read-only bundled plugins directory.</param>
    public IsolatedPluginRuntime(
        PluginRegistryStore? registryStore = null,
        ICommandIndexProvider? commandIndex = null,
        string? hostTargetFramework = null,
        string? bundledPluginsDirectory = null)
    {
        _registryStore = registryStore ?? new PluginRegistryStore();
        _bundledPluginsDirectory = string.IsNullOrWhiteSpace(bundledPluginsDirectory)
            ? null
            : bundledPluginsDirectory.Trim();
        CommandIndex = commandIndex ?? new FileCommandIndexProvider(_registryStore, _bundledPluginsDirectory);
        _hostTargetFramework = string.IsNullOrWhiteSpace(hostTargetFramework)
            ? TargetFrameworkSelector.CurrentHostTargetFramework
            : hostTargetFramework.Trim();
    }

    /// <inheritdoc />
    public ICommandIndexProvider CommandIndex { get; }

    /// <summary>Gets the plugin identifiers that have actually had a <see cref="PluginLoadContext"/> created during this runtime lifetime.</summary>
    public IReadOnlyCollection<string> LoadedPluginIds => _loadedContexts.Keys;

    /// <summary>Gets the loaded entry assemblies keyed by plugin identifier.</summary>
    public IReadOnlyDictionary<string, Assembly> LoadedPluginAssemblies => _loadedAssemblies;

    /// <summary>Returns the <see cref="PluginLoadContext"/> created for <paramref name="pluginId"/>, if loaded.</summary>
    public PluginLoadContext? GetLoadedContext(string pluginId)
    {
        return _loadedContexts.TryGetValue(pluginId, out var alc) ? alc : null;
    }

    /// <inheritdoc />
    public void Initialize(PluginInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Services.AddSingleton(_registryStore);
        context.Services.AddSingleton(CommandIndex);
        context.Services.AddSingleton<IPluginRuntime>(this);
        context.Services.AddSingleton(context.Options);

        var effectiveBundledDir = ResolveEffectiveBundledPluginsDirectory(context.Options);

        // Stage 1: Load command index cache only — ZERO PluginLoadContext created.
        IReadOnlyList<CommandIndexEntry> indexedEntries;
        try
        {
            if (CommandIndex is FileCommandIndexProvider fileProvider)
            {
                indexedEntries = fileProvider.GetEntries(
                    context.Paths,
                    effectiveBundledDir,
                    context.Host.HostApiVersion,
                    out var duplicateWarnings);

                foreach (var warning in duplicateWarnings)
                {
                    context.StandardError.WriteLine($"Warning: {warning}");
                }
            }
            else
            {
                indexedEntries = CommandIndex.GetEntries(context.Paths);
            }
        }
        catch (Exception ex) when (ex is PluginRegistryException or IOException)
        {
            context.StandardError.WriteLine($"Warning: failed to read plugin command index: {ex.Message}");
            return;
        }

        foreach (var entry in indexedEntries)
        {
            if (ReservedHostCommands.IsReserved(entry.Name))
            {
                continue;
            }

            context.RegisterPlaceholderCommand(entry);
        }

        // If no command token or token is a built-in host command, stay at Stage 1 (zero plugin ALCs).
        var firstToken = context.FirstCommandToken;
        if (string.IsNullOrWhiteSpace(firstToken) || ReservedHostCommands.IsReserved(firstToken))
        {
            return;
        }

        var matchedEntry = FindMatchingIndexEntry(indexedEntries, firstToken);
        if (matchedEntry is null)
        {
            return;
        }

        // Stage 2: Activate ONLY the single matched plugin on demand.
        ActivateSinglePlugin(context, indexedEntries, matchedEntry, effectiveBundledDir);
    }

    private void ActivateSinglePlugin(
        PluginInitializationContext context,
        IReadOnlyList<CommandIndexEntry> allIndexedEntries,
        CommandIndexEntry matchedEntry,
        string? effectiveBundledDir)
    {
        var pluginId = matchedEntry.PluginId;
        var ownedEntries = allIndexedEntries
            .Where(e => string.Equals(e.PluginId, pluginId, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (context.PluginBuilder is null)
        {
            FailAndDegrade(
                context,
                ownedEntries,
                pluginId,
                "Host did not supply an IPluginBuilder for Stage 2 plugin activation.",
                isBundled: false);
            return;
        }

        PluginRegistryEntry? registryEntry;
        try
        {
            var registryDoc = _registryStore.LoadEffectiveRegistry(
                context.Paths,
                effectiveBundledDir,
                context.Host.HostApiVersion);
            registryEntry = registryDoc.Plugins.FirstOrDefault(p =>
                string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is PluginRegistryException or IOException)
        {
            FailAndDegrade(context, ownedEntries, pluginId, $"Failed to read plugin registry: {ex.Message}", isBundled: false);
            return;
        }

        if (registryEntry is null)
        {
            FailAndDegrade(context, ownedEntries, pluginId, $"Plugin '{pluginId}' is present in command index but missing from plugins.json.", isBundled: false);
            return;
        }

        var isBundled = registryEntry.InstallKind == PluginInstallKind.Bundled;

        if (!registryEntry.Enabled || registryEntry.Status == PluginStatus.Degraded)
        {
            FailAndDegrade(
                context,
                ownedEntries,
                pluginId,
                registryEntry.DegradedReason ?? $"Plugin '{pluginId}' is currently {registryEntry.Status}.",
                isBundled);
            return;
        }

        if (string.IsNullOrWhiteSpace(registryEntry.InstallPath) || !Directory.Exists(registryEntry.InstallPath))
        {
            FailAndDegrade(
                context,
                ownedEntries,
                pluginId,
                $"Plugin directory '{registryEntry.InstallPath}' does not exist.",
                isBundled);
            return;
        }

        var manifestPath = Path.Combine(registryEntry.InstallPath, PluginManifest.FileName);
        if (!File.Exists(manifestPath))
        {
            FailAndDegrade(
                context,
                ownedEntries,
                pluginId,
                $"Manifest '{manifestPath}' is missing.",
                isBundled);
            return;
        }

        PluginManifest manifest;
        try
        {
            manifest = PluginManifestSerializer.LoadFromFile(manifestPath);
        }
        catch (Exception ex) when (ex is ManifestException or IOException)
        {
            FailAndDegrade(context, ownedEntries, pluginId, $"Invalid or corrupted manifest: {ex.Message}", isBundled);
            return;
        }

        var validation = ManifestValidator.Validate(
            manifest,
            hostApiVersion: context.Host.HostApiVersion,
            expectedPackageId: registryEntry.Id,
            expectedPackageVersion: registryEntry.Version);

        if (!validation.IsValid)
        {
            var prefix = validation.IsIncompatibleApi ? "incompatible-api: " : "invalid-manifest: ";
            FailAndDegrade(context, ownedEntries, pluginId, prefix + string.Join("; ", validation.Errors), isBundled);
            return;
        }

        // Verify SHA-256 integrity matching the exact file set for Installed/Bundled vs Linked plugins.
        Func<string, bool> payloadFilter = registryEntry.InstallKind == PluginInstallKind.Linked
            ? static relative => !(relative.IndexOf('/') < 0 && SharedContractWhitelist.IsShared(relative))
            : static relative => relative.StartsWith("dotrack/", StringComparison.OrdinalIgnoreCase);

        if (!PayloadChecksumCalculator.VerifyDirectoryIntegrity(
                registryEntry.InstallPath,
                manifest,
                out var integrityError,
                payloadFilter))
        {
            FailAndDegrade(context, ownedEntries, pluginId, $"integrity-check-failed: {integrityError}", isBundled);
            return;
        }

        var targetSelection = TargetFrameworkSelector.Select(manifest, _hostTargetFramework);
        if (!targetSelection.IsSuccess || targetSelection.Target is null)
        {
            FailAndDegrade(
                context,
                ownedEntries,
                pluginId,
                $"incompatible-tfm: {targetSelection.ErrorMessage}",
                isBundled);
            return;
        }

        var fullAssemblyPath = Path.GetFullPath(
            Path.Combine(registryEntry.InstallPath, targetSelection.Target.Assembly.Replace('/', Path.DirectorySeparatorChar)));

        if (!File.Exists(fullAssemblyPath))
        {
            FailAndDegrade(context, ownedEntries, pluginId, $"Plugin entry assembly '{fullAssemblyPath}' is missing.", isBundled);
            return;
        }

        PluginLoadContext? alc = null;
        try
        {
            alc = new PluginLoadContext(
                registryEntry.Id,
                fullAssemblyPath,
                isCollectible: context.Options.UseCollectibleLoadContext);

            var assembly = alc.LoadFromAssemblyPath(fullAssemblyPath);
            var entryType = assembly.GetType(targetSelection.Target.EntryType, throwOnError: false);

            if (entryType is null || !typeof(IDotrackPlugin).IsAssignableFrom(entryType))
            {
                throw new InvalidOperationException(
                    $"Entry type '{targetSelection.Target.EntryType}' was not found or does not implement {nameof(IDotrackPlugin)}.");
            }

            if (Activator.CreateInstance(entryType) is not IDotrackPlugin pluginInstance)
            {
                throw new InvalidOperationException(
                    $"Failed to instantiate plugin entry type '{entryType.FullName}'.");
            }

            // Execute plugin configuration directly on the host's IPluginBuilder (never BuildServiceProvider early).
            // When deferred commit is wired by the host, a throwing Configure() leaves host commands/services untouched.
            if (context.CommitPluginRegistration is not null)
            {
                pluginInstance.Configure(context.PluginBuilder);
                RemovePluginPlaceholders(context, ownedEntries);
                context.CommitPluginRegistration();
            }
            else
            {
                RemovePluginPlaceholders(context, ownedEntries);
                pluginInstance.Configure(context.PluginBuilder);
            }

            _loadedContexts[registryEntry.Id] = alc;
            _loadedAssemblies[registryEntry.Id] = assembly;
        }
        catch (Exception ex)
        {
            if (alc is not null && alc.IsCollectible)
            {
                alc.Unload();
            }

            FailAndDegrade(
                context,
                ownedEntries,
                pluginId,
                $"activation-failed: {ex.GetType().Name}: {ex.Message}",
                isBundled);
        }
    }

    private string? ResolveEffectiveBundledPluginsDirectory(PluginHostOptions? options)
    {
        if (options is not null && !string.IsNullOrWhiteSpace(options.BundledPluginsDirectory))
        {
            return options.BundledPluginsDirectory.Trim();
        }

        return _bundledPluginsDirectory;
    }

    private void FailAndDegrade(
        PluginInitializationContext context,
        IReadOnlyList<CommandIndexEntry> ownedEntries,
        string pluginId,
        string reason,
        bool isBundled)
    {
        if (!isBundled)
        {
            try
            {
                _registryStore.MarkDegraded(context.Paths, pluginId, reason);
            }
            catch (Exception ex) when (ex is PluginRegistryException or IOException)
            {
                context.StandardError.WriteLine(
                    $"Warning: unable to persist degraded state for plugin '{pluginId}': {ex.Message}");
            }
        }

        var diagnostic = isBundled
            ? $"Bundled plugin '{pluginId}' is degraded and cannot be loaded: {reason} " +
              $"Reinstall the {context.Host.ApplicationName} bundle or install a user override via '{context.Host.CommandName} plugin install {pluginId}'."
            : $"Plugin '{pluginId}' is degraded and cannot be loaded: {reason} " +
              $"Run '{context.Host.CommandName} plugin uninstall {pluginId}' or reinstall a compatible version.";

        RemovePluginPlaceholders(context, ownedEntries);

        if (context.RegisterDegradedCommand is not null)
        {
            foreach (var entry in ownedEntries)
            {
                context.RegisterDegradedCommand(entry, diagnostic);
            }
        }
        else
        {
            context.StandardError.WriteLine($"Error [{pluginId}]: {diagnostic}");
        }
    }

    private static void RemovePluginPlaceholders(
        PluginInitializationContext context,
        IReadOnlyList<CommandIndexEntry> ownedEntries)
    {
        if (context.RemovePlaceholderCommand is null)
        {
            return;
        }

        foreach (var entry in ownedEntries)
        {
            context.RemovePlaceholderCommand(entry.Name);
        }
    }

    private static CommandIndexEntry? FindMatchingIndexEntry(
        IReadOnlyList<CommandIndexEntry> entries,
        string token)
    {
        foreach (var entry in entries)
        {
            if (string.Equals(entry.Name, token, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }

            if (entry.Aliases is not null)
            {
                foreach (var alias in entry.Aliases)
                {
                    if (string.Equals(alias, token, StringComparison.OrdinalIgnoreCase))
                    {
                        return entry;
                    }
                }
            }
        }

        return null;
    }
}
