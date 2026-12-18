using System.Reflection;
using Dotrack.Abstractions.Commands;
using Dotrack.Core.Commands;
using Dotrack.Core.Execution;
using Xunit;

namespace Dotrack.Core.Tests.Commands;

public sealed class CommandRegistryTests
{
    [Fact]
    public void DotrackCorePublicApi_MustNotLeakSystemCommandLineTypes()
    {
        var coreAssembly = typeof(CommandEngine).Assembly;
        var exportedTypes = coreAssembly.GetExportedTypes();
        Assert.NotEmpty(exportedTypes);

        foreach (var type in exportedTypes)
        {
            AssertNoParserLeak(type, type.FullName ?? type.Name);

            if (type.BaseType is not null)
            {
                AssertNoParserLeak(type.BaseType, $"{type.Name} base");
            }

            foreach (var iface in type.GetInterfaces())
            {
                AssertNoParserLeak(iface, $"{type.Name} interface");
            }

            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                AssertNoParserLeak(prop.PropertyType, $"{type.Name}.{prop.Name}");
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                AssertNoParserLeak(method.ReturnType, $"{type.Name}.{method.Name} return");
                foreach (var p in method.GetParameters())
                {
                    AssertNoParserLeak(p.ParameterType, $"{type.Name}.{method.Name}({p.Name})");
                }
            }
        }
    }

    [Fact]
    public void Build_SupportsMultiLevelHierarchyViaGenericBaseAndParentAttributeRegardlessOfOrder()
    {
        var registry = new CommandRegistry()
            .AddCommand<Level3AttrCommand>()
            .AddCommand<Level2ChildCommand>()
            .AddCommand<Level1GroupCommand>();

        var roots = registry.Build();
        var root = Assert.Single(roots);
        Assert.Equal("cloud", root.Name);
        Assert.Equal("cloud", root.FullPath);
        Assert.False(root.HasExecutionBody);

        var level2 = Assert.Single(root.SubCommands);
        Assert.Equal("vm", level2.Name);
        Assert.Equal("cloud vm", level2.FullPath);
        Assert.False(level2.HasExecutionBody);

        var level3 = Assert.Single(level2.SubCommands);
        Assert.Equal("restart", level3.Name);
        Assert.Equal("cloud vm restart", level3.FullPath);
        Assert.True(level3.HasExecutionBody);
    }

    [Fact]
    public void Build_SupportsStage1PlaceholdersAndRemoval()
    {
        var registry = new CommandRegistry()
            .AddPlaceholderCommand("deploy", "Lazy plugin command", ["dep"], pluginId: "Acme.Deploy");

        var roots = registry.Build();
        var placeholder = Assert.Single(roots);
        Assert.True(placeholder.IsPlaceholder);
        Assert.Equal("Acme.Deploy", placeholder.PluginId);
        Assert.Equal(["dep"], placeholder.Aliases);
        Assert.True(placeholder.AllowUnmatchedTokens);
        Assert.False(placeholder.HasExecutionBody);

        Assert.True(registry.RemovePlaceholderCommand("deploy"));
        Assert.Empty(registry.Build());
    }

    [Fact]
    public void Build_DuplicateSiblingCommandName_ThrowsCommandRegistrationException()
    {
        var registry = new CommandRegistry()
            .AddCommand<DupNameACommand>()
            .AddCommand<DupNameBCommand>();

        var ex = Assert.Throws<CommandRegistrationException>(() => registry.Build());
        Assert.Equal("alpha", ex.ConflictSymbol);
    }

    [Fact]
    public void Build_CommandAliasConflictAtSameLevel_ThrowsCommandRegistrationException()
    {
        var registry = new CommandRegistry()
            .AddCommand<AliasOwnerCommand>()
            .AddCommand<AliasColliderCommand>();

        var ex = Assert.Throws<CommandRegistrationException>(() => registry.Build());
        Assert.Equal("sh", ex.ConflictSymbol);
    }

    [Fact]
    public void Build_CaseSensitiveOptionAliases_DoNotConflict()
    {
        var registry = new CommandRegistry().AddCommand<CaseSensitiveOptionsCommand>();
        var roots = registry.Build();

        var cmd = Assert.Single(roots);
        Assert.Equal(4, cmd.Options.Count);
    }

    [Fact]
    public void Build_DuplicateOptionAliasWithinSameCommand_ThrowsCommandRegistrationException()
    {
        var registry = new CommandRegistry().AddCommand<DuplicateOptionCommand>();

        var ex = Assert.Throws<CommandRegistrationException>(() => registry.Build());
        Assert.Equal("-k", ex.ConflictSymbol);
    }

    [Fact]
    public void Build_DuplicateArgumentOrder_ThrowsCommandRegistrationException()
    {
        var registry = new CommandRegistry().AddCommand<DuplicateArgumentOrderCommand>();

        Assert.Throws<CommandRegistrationException>(() => registry.Build());
    }

    [Fact]
    public void Build_CollectionArgumentNotAtMaxOrder_ThrowsCommandRegistrationException()
    {
        var registry = new CommandRegistry().AddCommand<NonTrailingCollectionArgumentCommand>();

        var ex = Assert.Throws<CommandRegistrationException>(() => registry.Build());
        Assert.Contains("must be the last argument", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_CollectionArgumentAtMaxOrder_SucceedsAndSortsArguments()
    {
        var registry = new CommandRegistry().AddCommand<ValidTrailingCollectionArgumentCommand>();

        var cmd = Assert.Single(registry.Build());
        Assert.Equal(2, cmd.Arguments.Count);
        Assert.Equal(0, cmd.Arguments[0].Order);
        Assert.Equal("destination", cmd.Arguments[0].Name);
        Assert.False(cmd.Arguments[0].IsCollection);
        Assert.Equal(1, cmd.Arguments[1].Order);
        Assert.Equal("sources", cmd.Arguments[1].Name);
        Assert.True(cmd.Arguments[1].IsCollection);
    }

    [Fact]
    public void Build_CircularParentHierarchy_ThrowsCommandRegistrationException()
    {
        var registry = new CommandRegistry()
            .AddCommand<CycleACommand>()
            .AddCommand<CycleBCommand>();

        Assert.Throws<CommandRegistrationException>(() => registry.Build());
    }

    [Fact]
    public void Build_UnregisteredParent_ThrowsCommandRegistrationException()
    {
        var registry = new CommandRegistry().AddCommand<Level2ChildCommand>();

        Assert.Throws<CommandRegistrationException>(() => registry.Build());
    }

    [Fact]
    public void Build_ConflictingGenericBaseAndParentAttribute_ThrowsCommandRegistrationException()
    {
        var registry = new CommandRegistry()
            .AddCommand<Level1GroupCommand>()
            .AddCommand<Level2ChildCommand>()
            .AddCommand<ConflictingParentCommand>();

        Assert.Throws<CommandRegistrationException>(() => registry.Build());
    }

    [Fact]
    public void Build_ProgrammaticNegativeArgumentOrder_ThrowsCommandRegistrationException()
    {
        var registry = new CommandRegistry()
            .AddCommand("bad", cmd => cmd.AddArgument<string>(-1, "first"));

        Assert.Throws<CommandRegistrationException>(() => registry.Build());
    }

    private static void AssertNoParserLeak(Type type, string location)
    {
        var asmName = type.Assembly.GetName().Name ?? string.Empty;
        Assert.False(
            asmName.Equals("System.CommandLine", StringComparison.OrdinalIgnoreCase) ||
            asmName.StartsWith("System.CommandLine.", StringComparison.OrdinalIgnoreCase),
            $"Dotrack.Core public surface '{location}' leaks System.CommandLine via '{type.FullName}'.");

        if (type.IsGenericType)
        {
            foreach (var arg in type.GetGenericArguments())
            {
                AssertNoParserLeak(arg, location);
            }
        }
    }

    [Command("cloud", Description = "Cloud management")]
    private sealed class Level1GroupCommand : CommandBase;

    [Command("vm", Description = "Virtual machine group")]
    private sealed class Level2ChildCommand : CommandBase<Level1GroupCommand>;

    [Command("restart", Description = "Restart VM")]
    [ParentCommand(typeof(Level2ChildCommand))]
    private sealed class Level3AttrCommand : CommandBase
    {
        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(ExitCodes.Success);
    }

    [Command("alpha")]
    private sealed class DupNameACommand : CommandBase;

    [Command("alpha")]
    private sealed class DupNameBCommand : CommandBase;

    [Command("shell", Aliases = ["sh"])]
    private sealed class AliasOwnerCommand : CommandBase;

    [Command("sh")]
    private sealed class AliasColliderCommand : CommandBase;

    [Command("cases")]
    private sealed class CaseSensitiveOptionsCommand : CommandBase
    {
        [Option("-o|--overwrite")]
        public bool Overwrite { get; set; }

        [Option("-O|--output-file")]
        public string? OutputFile { get; set; }

        [Option("-u|--user")]
        public string? User { get; set; }

        [Option("-U|--upper-user")]
        public string? UpperUser { get; set; }
    }

    [Command("dup-opt")]
    private sealed class DuplicateOptionCommand : CommandBase
    {
        [Option("-k|--key")]
        public string? Key { get; set; }

        [Option("-k|--kind")]
        public string? Kind { get; set; }
    }

    [Command("dup-arg")]
    private sealed class DuplicateArgumentOrderCommand : CommandBase
    {
        [Argument(0, "a")]
        public string? A { get; set; }

        [Argument(0, "b")]
        public string? B { get; set; }
    }

    [Command("bad-trail")]
    private sealed class NonTrailingCollectionArgumentCommand : CommandBase
    {
        [Argument(0, "items")]
        public string[] Items { get; set; } = [];

        [Argument(1, "tail")]
        public string? Tail { get; set; }
    }

    [Command("good-trail")]
    private sealed class ValidTrailingCollectionArgumentCommand : CommandBase
    {
        [Argument(1, "sources")]
        public IReadOnlyList<string> Sources { get; set; } = [];

        [Argument(0, "destination")]
        public string Destination { get; set; } = string.Empty;
    }

    [Command("cycle-a")]
    [ParentCommand(typeof(CycleBCommand))]
    private sealed class CycleACommand : CommandBase;

    [Command("cycle-b")]
    [ParentCommand(typeof(CycleACommand))]
    private sealed class CycleBCommand : CommandBase;

    [Command("conflict-parent")]
    [ParentCommand(typeof(Level2ChildCommand))]
    private sealed class ConflictingParentCommand : CommandBase<Level1GroupCommand>;
}
