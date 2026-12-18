using System.Reflection;
using System.Runtime.Loader;
using Dotrack.Plugins.Manifest;

namespace Dotrack.Plugins.Loading;

/// <summary>
/// Isolated <see cref="AssemblyLoadContext"/> for a single Dotrack plugin.
/// Resolution strictly follows the 3-step contract:
/// 1) 5-assembly <see cref="SharedContractWhitelist"/> delegated to <see cref="AssemblyLoadContext.Default"/>;
/// 2) Plugin-private dependencies resolved via <see cref="AssemblyDependencyResolver"/> (<c>.deps.json</c>);
/// 3) <see langword="null"/> fallback to <see cref="AssemblyLoadContext.Default"/> for shared framework BCL assemblies.
/// </summary>
public sealed class PluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginLoadContext"/> class.
    /// </summary>
    /// <param name="pluginId">The plugin identifier used to name the load context.</param>
    /// <param name="pluginAssemblyPath">The full path to the plugin entry assembly (sibling to its <c>.deps.json</c>).</param>
    /// <param name="isCollectible">Whether the load context is collectible (defaults to <see langword="false"/> for short-lived CLI processes).</param>
    public PluginLoadContext(string pluginId, string pluginAssemblyPath, bool isCollectible = false)
        : base($"Dotrack.Plugin:{pluginId}", isCollectible)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginAssemblyPath);

        PluginId = pluginId;
        PluginAssemblyPath = pluginAssemblyPath;
        _resolver = new AssemblyDependencyResolver(pluginAssemblyPath);
    }

    /// <summary>Gets the owning plugin identifier.</summary>
    public string PluginId { get; }

    /// <summary>Gets the full path to the plugin entry assembly.</summary>
    public string PluginAssemblyPath { get; }

    /// <inheritdoc />
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        ArgumentNullException.ThrowIfNull(assemblyName);

        // Step 1: Explicit 5-assembly shared contract whitelist always delegates to Default ALC
        // so type identity across the host-plugin boundary never splits even if a duplicate DLL sits in the plugin directory.
        if (!string.IsNullOrEmpty(assemblyName.Name) &&
            SharedContractWhitelist.IsShared(assemblyName.Name))
        {
            return Default.LoadFromAssemblyName(assemblyName);
        }

        // Step 2: Resolve plugin-private managed dependencies from the plugin's .deps.json.
        var assemblyPath = _resolver.ResolveAssemblyToPath(assemblyName);
        if (!string.IsNullOrEmpty(assemblyPath))
        {
            return LoadFromAssemblyPath(assemblyPath);
        }

        // Step 3: Fall back to Default ALC for .NET shared framework BCL assemblies.
        return null;
    }

    /// <inheritdoc />
    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unmanagedDllName);

        var libraryPath = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (!string.IsNullOrEmpty(libraryPath))
        {
            return LoadUnmanagedDllFromPath(libraryPath);
        }

        return IntPtr.Zero;
    }
}
