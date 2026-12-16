using System.Reflection;
using DotRack.Abstractions.Commands;
using Xunit;

namespace DotRack.Abstractions.Tests;

public sealed class ContractPurityTests
{
    private static readonly Assembly AbstractionsAssembly = typeof(ICommand).Assembly;

    private static readonly HashSet<string> AllowedSharedExternalAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.Extensions.Configuration.Abstractions",
        "Microsoft.Extensions.DependencyInjection.Abstractions",
        "Microsoft.Extensions.Logging.Abstractions",
        "Microsoft.Extensions.Primitives",
    };

    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "System.CommandLine",
        "NuGet",
        "DotRack.Core",
        "DotRack.Plugins",
        "DotRack.Host",
        "DotRack.Sdk",
        "McMaster",
    ];

    [Fact]
    public void ReferencedAssemblies_MustNotContainParserNuGetOrHostInternalAssemblies()
    {
        var referencedAssemblies = AbstractionsAssembly.GetReferencedAssemblies();

        foreach (var reference in referencedAssemblies)
        {
            var name = reference.Name;
            Assert.False(string.IsNullOrWhiteSpace(name), "Referenced assembly name must not be empty.");

            foreach (var forbiddenPrefix in ForbiddenAssemblyPrefixes)
            {
                Assert.False(
                    name.Equals(forbiddenPrefix, StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith($"{forbiddenPrefix}.", StringComparison.OrdinalIgnoreCase),
                    $"DotRack.Abstractions must not reference forbidden assembly '{name}'.");
            }
        }
    }

    [Fact]
    public void ReferencedAssemblies_NonBclReferencesMustStayWithinSharedWhitelistAtNet8LowerBound()
    {
        var referencedAssemblies = AbstractionsAssembly.GetReferencedAssemblies();

        var externalReferences = referencedAssemblies
            .Where(static reference => !IsBclAssembly(reference.Name))
            .ToArray();

        Assert.NotEmpty(externalReferences);

        foreach (var reference in externalReferences)
        {
            Assert.NotNull(reference.Name);
            Assert.Contains(reference.Name, AllowedSharedExternalAssemblies);
            Assert.NotNull(reference.Version);
            Assert.Equal(8, reference.Version.Major);
            Assert.Equal(0, reference.Version.Minor);
        }
    }

    [Fact]
    public void ExportedTypes_MustNotLeakForbiddenNamespacesOrAssembliesInPublicSignatures()
    {
        var exportedTypes = AbstractionsAssembly.GetExportedTypes();
        Assert.NotEmpty(exportedTypes);

        foreach (var type in exportedTypes)
        {
            AssertTypeIsPure(type, type.FullName ?? type.Name);

            if (type.BaseType is not null)
            {
                AssertTypeIsPure(type.BaseType, $"{type.Name} base type");
            }

            foreach (var iface in type.GetInterfaces())
            {
                AssertTypeIsPure(iface, $"{type.Name} interface");
            }

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                AssertTypeIsPure(property.PropertyType, $"{type.Name}.{property.Name}");
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                AssertTypeIsPure(method.ReturnType, $"{type.Name}.{method.Name} return");
                foreach (var parameter in method.GetParameters())
                {
                    AssertTypeIsPure(parameter.ParameterType, $"{type.Name}.{method.Name}({parameter.Name})");
                }
            }

            foreach (var ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            {
                foreach (var parameter in ctor.GetParameters())
                {
                    AssertTypeIsPure(parameter.ParameterType, $"{type.Name}.ctor({parameter.Name})");
                }
            }
        }
    }

    private static bool IsBclAssembly(string? assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName))
        {
            return false;
        }

        if (assemblyName.Equals("System.CommandLine", StringComparison.OrdinalIgnoreCase) ||
            assemblyName.StartsWith("System.CommandLine.", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return assemblyName.Equals("System.Runtime", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.Equals("netstandard", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.Equals("mscorlib", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("System.", StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertTypeIsPure(Type type, string memberLocation)
    {
        var assemblyName = type.Assembly.GetName().Name ?? string.Empty;
        foreach (var forbiddenPrefix in ForbiddenAssemblyPrefixes)
        {
            Assert.False(
                assemblyName.Equals(forbiddenPrefix, StringComparison.OrdinalIgnoreCase) ||
                assemblyName.StartsWith($"{forbiddenPrefix}.", StringComparison.OrdinalIgnoreCase),
                $"Public signature at '{memberLocation}' leaks forbidden assembly '{assemblyName}' via '{type.FullName}'.");
        }

        if (type.IsGenericType)
        {
            foreach (var genericArg in type.GetGenericArguments())
            {
                AssertTypeIsPure(genericArg, memberLocation);
            }
        }
    }
}
