using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Host;
using DotRack.Abstractions.Output;
using DotRack.Abstractions.Plugins;
using DotRack.Abstractions.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace DotRack.Abstractions.Tests;

public sealed class CommandContractsTests
{
    [Fact]
    public void CommandAttribute_TrimsNameAndStoresMetadata()
    {
        var attr = new CommandAttribute("  deploy  ")
        {
            Aliases = ["dep", "d"],
            Description = "Deploy artifacts",
            AllowUnmatchedTokens = true,
            Hidden = true,
        };

        Assert.Equal("deploy", attr.Name);
        Assert.Equal(["dep", "d"], attr.Aliases);
        Assert.Equal("Deploy artifacts", attr.Description);
        Assert.True(attr.AllowUnmatchedTokens);
        Assert.True(attr.Hidden);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CommandAttribute_EmptyOrWhitespaceName_ThrowsArgumentException(string invalidName)
    {
        Assert.Throws<ArgumentException>(() => new CommandAttribute(invalidName));
    }

    [Fact]
    public void OptionAttribute_PipeTemplate_ParsesPrimaryLongNameAndShortAlias()
    {
        var attr = new OptionAttribute("-k|--key")
        {
            Description = "Configuration key",
            Required = true,
            ValueName = "KEY",
        };

        Assert.Equal("-k|--key", attr.Template);
        Assert.Equal("--key", attr.Name);
        Assert.Equal(["-k"], attr.Aliases);
        Assert.Equal(["--key", "-k"], attr.GetNames());
        Assert.Equal("Configuration key", attr.Description);
        Assert.True(attr.Required);
        Assert.Equal("KEY", attr.ValueName);
    }

    [Fact]
    public void OptionAttribute_MultiLetterShortAliasWithWhitespace_TrimsAndPreservesCase()
    {
        var attr = new OptionAttribute("  -pv | --product-version | -PV  ");

        Assert.Equal("--product-version", attr.Name);
        Assert.Equal(["-pv", "-PV"], attr.Aliases);
        Assert.Equal(["--product-version", "-pv", "-PV"], attr.GetNames());
    }

    [Fact]
    public void OptionAttribute_ExplicitNameAndAliases_WorksWithoutTemplate()
    {
        var attr = new OptionAttribute
        {
            Name = "--output-file",
            Aliases = ["-O"],
            Required = false,
            Description = "Target output path",
        };

        Assert.Null(attr.Template);
        Assert.Equal("--output-file", attr.Name);
        Assert.Equal(["-O"], attr.Aliases);
        Assert.Equal(["--output-file", "-O"], attr.GetNames());
    }

    [Fact]
    public void OptionAttribute_TemplateCombinedWithAdditionalAliases_RetainsAllDistinctNames()
    {
        var attr = new OptionAttribute("-k|--key")
        {
            Aliases = ["--config-key"],
        };

        Assert.Equal(["--key", "-k", "--config-key"], attr.GetNames());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("-k|")]
    [InlineData("|--key")]
    [InlineData("-k|   |--key")]
    public void OptionAttribute_InvalidTemplate_ThrowsArgumentException(string invalidTemplate)
    {
        Assert.Throws<ArgumentException>(() => new OptionAttribute(invalidTemplate));
    }

    [Fact]
    public void ArgumentAttribute_EnforcesNonNegativeOrderAndStoresMetadata()
    {
        var arg0 = new ArgumentAttribute(0, "  source  ")
        {
            Description = "Source path",
            Required = true,
        };

        Assert.Equal(0, arg0.Order);
        Assert.Equal("source", arg0.Name);
        Assert.Equal("Source path", arg0.Description);
        Assert.True(arg0.Required);

        var arg1 = new ArgumentAttribute(1);
        Assert.Equal(1, arg1.Order);
        Assert.Null(arg1.Name);

        Assert.Throws<ArgumentOutOfRangeException>(() => new ArgumentAttribute(-1));
        Assert.Throws<ArgumentException>(() => new ArgumentAttribute(0, "   "));
    }

    [Fact]
    public void ParentCommandAttribute_StoresParentTypeAndRejectsNull()
    {
        var attr = new ParentCommandAttribute(typeof(SampleParentCommand));
        Assert.Equal(typeof(SampleParentCommand), attr.ParentCommandType);
        Assert.Throws<ArgumentNullException>(() => new ParentCommandAttribute(null!));
    }

    [Fact]
    public async Task CommandBase_DefaultExecuteAsync_ReturnsSuccessAndValidatesContext()
    {
        var parent = new SampleParentCommand();
        var child = new SampleChildCommand();

        Assert.IsAssignableFrom<CommandBase<SampleParentCommand>>(child);
        Assert.Equal(ExitCodes.Success, await parent.ExecuteAsync(new StubCommandContext()));
        await Assert.ThrowsAsync<ArgumentNullException>(() => parent.ExecuteAsync(null!));
    }

    [Fact]
    public void PluginMetadataAttribute_StoresMetadataAndValidatesId()
    {
        var attr = new PluginMetadataAttribute("  Acme.Tools.Sample  ")
        {
            DisplayName = "Sample Plugin",
            Description = "Example description",
            HostApiVersion = HostApiVersion.CurrentVersionString,
            MinHostVersion = "0.1.0",
            Authors = ["Acme"],
        };

        Assert.Equal("Acme.Tools.Sample", attr.Id);
        Assert.Equal("Sample Plugin", attr.DisplayName);
        Assert.Equal("Example description", attr.Description);
        Assert.Equal("0.2", attr.HostApiVersion);
        Assert.Equal("0.1.0", attr.MinHostVersion);
        Assert.Equal(["Acme"], attr.Authors);

        var defaultAttr = new PluginMetadataAttribute();
        Assert.Null(defaultAttr.Id);
        Assert.Empty(defaultAttr.Authors);

        Assert.Throws<ArgumentException>(() => new PluginMetadataAttribute("   "));
    }

    [Fact]
    public void OutputFormat_ExposesTextAndJsonValues()
    {
        Assert.Equal(0, (int)OutputFormat.Text);
        Assert.Equal(1, (int)OutputFormat.Json);
    }

    [Fact]
    public void SecretStoreContracts_DefaultOptionsAndExceptionConstructorsWork()
    {
        var options = new SecretStoreOptions();
        Assert.False(options.AllowClearTextFallback);
        options.AllowClearTextFallback = true;
        Assert.True(options.AllowClearTextFallback);

        var defaultEx = new SecretStoreException();
        Assert.NotNull(defaultEx.Message);

        var msgEx = new SecretStoreException("keyring unavailable");
        Assert.Equal("keyring unavailable", msgEx.Message);

        var inner = new IOException("io failure");
        var wrappedEx = new SecretStoreException("secret write failed", inner);
        Assert.Equal("secret write failed", wrappedEx.Message);
        Assert.Same(inner, wrappedEx.InnerException);
    }

    [Command("sample", Description = "Sample group command")]
    private sealed class SampleParentCommand : CommandBase;

    [Command("run", Description = "Sample child command")]
    private sealed class SampleChildCommand : CommandBase<SampleParentCommand>;

    private sealed class StubCommandContext : ICommandContext
    {
        public OutputFormat Format => OutputFormat.Text;

        public IOutputWriter Output => throw new NotSupportedException();

        public ICommandStreams Streams => throw new NotSupportedException();

        public ISecretStore Secrets => throw new NotSupportedException();

        public IServiceProvider Services => throw new NotSupportedException();

        public IConfiguration Configuration => throw new NotSupportedException();

        public IHostMetadata Host => throw new NotSupportedException();

        public IHostPaths Paths => throw new NotSupportedException();

        public bool IsVerbose => false;

        public string ActiveProfile => "default";

        public IReadOnlyList<string> UnmatchedTokens => [];

        public bool HasOption(string name) => false;

        public bool TryGetOptionValue<T>(string name, out T? value)
        {
            value = default;
            return false;
        }

        public bool TryGetArgumentValue<T>(string name, out T? value)
        {
            value = default;
            return false;
        }
    }
}
