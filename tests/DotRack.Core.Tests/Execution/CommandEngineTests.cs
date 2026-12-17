using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Core.Commands;
using DotRack.Core.Execution;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DotRack.Core.Tests.Execution;

public sealed class CommandEngineTests
{
    [Fact]
    public async Task StrongTypeBindingMatrix_BindsAllScalarNullableCollectionAndDefaultTypes()
    {
        var captured = new TypedCommandCapture();
        var registry = new CommandRegistry().AddCommand<TypedMatrixCommand>();
        var engine = new CommandEngine(registry);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(
            stdout,
            stderr,
            services => services.AddSingleton(captured));

        var guid = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var timestamp = "2026-12-16T10:30:00+08:00";

        var exitCode = await engine.InvokeAsync(
            [
                "matrix",
                "--str", "hello",
                "--flag",
                "--nullable-flag",
                "--int", "42",
                "--long", "9000000000",
                "--double", "3.14",
                "--decimal", "19.95",
                "--mode", "release",
                "--guid", guid.ToString(),
                "--timeout", "00:01:30",
                "--when", timestamp,
                "--uri", "https://example.com/api",
                "--file", "sample.txt",
                "--dir", "work",
                "--nullable-int", "7",
                "--nums", "10",
                "--nums", "20",
                "target-0",
                "tail-a",
                "tail-b",
            ],
            options);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.NotNull(captured.Command);

        var cmd = captured.Command!;
        Assert.Equal("hello", cmd.Text);
        Assert.True(cmd.Flag);
        Assert.True(cmd.NullableFlag);
        Assert.Equal(42, cmd.IntValue);
        Assert.Equal(9000000000L, cmd.LongValue);
        Assert.Equal(3.14, cmd.DoubleValue, precision: 5);
        Assert.Equal(19.95m, cmd.DecimalValue);
        Assert.Equal(BuildMode.Release, cmd.Mode);
        Assert.Equal(guid, cmd.Id);
        Assert.Equal(TimeSpan.FromSeconds(90), cmd.Timeout);
        Assert.Equal(DateTimeOffset.Parse(timestamp, System.Globalization.CultureInfo.InvariantCulture), cmd.When);
        Assert.Equal(new Uri("https://example.com/api"), cmd.Endpoint);
        Assert.Equal("sample.txt", cmd.InputFile?.Name);
        Assert.Equal("work", cmd.WorkDir?.Name);
        Assert.Equal(7, cmd.NullableInt);
        Assert.Equal(99, cmd.DefaultRetries); // Omitted option preserves C# initializer default!
        Assert.Equal([10, 20], cmd.Numbers);
        Assert.Equal("target-0", cmd.FirstArg);
        Assert.Equal(["tail-a", "tail-b"], cmd.TrailingArgs);
    }

    [Fact]
    public async Task MultiLetterShortAliasesAndPosixBundling_WorkTogetherCleanly()
    {
        var captured = new PackCommandCapture();
        var engine = new CommandEngine(new CommandRegistry().AddCommand<PackAliasesCommand>());

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(
            stdout,
            stderr,
            services => services.AddSingleton(captured));

        var exitCode = await engine.InvokeAsync(
            ["pack", "-pv", "1.2.3", "-fv", "4.5.6", "-sv", "7.8.9", "-rq"],
            options);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.Equal("1.2.3", captured.ProductVersion);
        Assert.Equal("4.5.6", captured.FileVersion);
        Assert.Equal("7.8.9", captured.SemanticVersion);
        Assert.True(captured.Recursive);
        Assert.True(captured.Quiet);
    }

    [Fact]
    public async Task CaseSensitiveShortOptions_BindIndependentlyWithoutCollision()
    {
        var captured = new CaseOptionCapture();
        var engine = new CommandEngine(new CommandRegistry().AddCommand<CaseOptionsCommand>());

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(
            stdout,
            stderr,
            services => services.AddSingleton(captured));

        var exitCode = await engine.InvokeAsync(
            ["xfer", "-o", "-O", "archive.tar", "-u", "alice", "-U", "ADMIN"],
            options);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.True(captured.Overwrite);
        Assert.Equal("archive.tar", captured.OutputFile);
        Assert.Equal("alice", captured.LowerUser);
        Assert.Equal("ADMIN", captured.UpperUser);
    }

    [Fact]
    public async Task MultiValueOption_DoesNotSwallowTrailingPositionalArgument()
    {
        var captured = new CurlCapture();
        var engine = new CommandEngine(new CommandRegistry().AddCommand<CurlCommand>());

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(
            stdout,
            stderr,
            services => services.AddSingleton(captured));

        var exitCode = await engine.InvokeAsync(
            ["curl", "-H", "A:1", "https://example.com"],
            options);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(["A:1"], captured.Headers);
        Assert.Equal("https://example.com", captured.Url);

        // Multiple repeated -H occurrences before positional URL
        var exitCode2 = await engine.InvokeAsync(
            ["curl", "-H", "A:1", "-H", "B:2", "https://example.org/data"],
            options);

        Assert.Equal(ExitCodes.Success, exitCode2);
        Assert.Equal(["A:1", "B:2"], captured.Headers);
        Assert.Equal("https://example.org/data", captured.Url);
    }

    [Fact]
    public async Task GlobalOutputOption_SubcommandLocalShadowingAndOutputFormatFallback()
    {
        var captured = new CurlCapture();
        var registry = new CommandRegistry()
            .AddCommand<CurlCommand>()
            .AddCommand<StatusCommand>();
        var engine = new CommandEngine(registry);

        // 1. Subcommand shadows --output with a file path (even literally named "json"), format stays Text.
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var options = TestFixtures.CreateInvocationOptions(stdout, stderr, s => s.AddSingleton(captured));
            var exitCode = await engine.InvokeAsync(
                ["curl", "--output", "json", "https://example.com"],
                options);

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.Equal("json", captured.OutputFile);
            Assert.Equal(OutputFormat.Text, captured.ObservedFormat);
        }

        // 2. Subcommand shadows --output while --output-format json selects Json output format!
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var options = TestFixtures.CreateInvocationOptions(stdout, stderr, s => s.AddSingleton(captured));
            var exitCode = await engine.InvokeAsync(
                ["curl", "--output", "out.bin", "--output-format", "json", "https://example.com"],
                options);

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.Equal("out.bin", captured.OutputFile);
            Assert.Equal(OutputFormat.Json, captured.ObservedFormat);
        }

        // 3. Subcommand shadows --output while DOTRACK_OUTPUT=json selects Json output format!
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var env = new Dictionary<string, string?> { ["DOTRACK_OUTPUT"] = "json" };
            var options = TestFixtures.CreateInvocationOptions(
                stdout,
                stderr,
                s => s.AddSingleton(captured),
                environmentVariables: env);

            var exitCode = await engine.InvokeAsync(
                ["curl", "-o", "body.dat", "https://example.com"],
                options);

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.Equal("body.dat", captured.OutputFile);
            Assert.Equal(OutputFormat.Json, captured.ObservedFormat);
        }

        // 4. Non-shadowing command honors global --output json and rejects invalid format with exit code 2.
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var options = TestFixtures.CreateInvocationOptions(stdout, stderr);
            var okCode = await engine.InvokeAsync(["status", "--output", "json"], options);
            Assert.Equal(ExitCodes.Success, okCode);
            using var doc = JsonDocument.Parse(stdout.ToString());
            Assert.Equal("healthy", doc.RootElement.GetProperty("status").GetString());
        }

        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var options = TestFixtures.CreateInvocationOptions(stdout, stderr);
            var badCode = await engine.InvokeAsync(["status", "--output", "yaml"], options);
            Assert.Equal(ExitCodes.UsageError, badCode);
            Assert.Empty(stdout.ToString());
            Assert.Contains("--output", stderr.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task GroupOnlyParentCommand_InvokedDirectlyRendersHelpToStdoutAndReturnsZero()
    {
        var registry = new CommandRegistry()
            .AddCommand<ConfigGroupCommand>()
            .AddCommand<ConfigShowSubCommand>();
        var engine = new CommandEngine(registry);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(stdout, stderr);

        var exitCode = await engine.InvokeAsync(["config"], options);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(stderr.ToString());
        var helpText = stdout.ToString();
        Assert.Contains("Manage configuration", helpText, StringComparison.Ordinal);
        Assert.Contains("show", helpText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("-?")]
    [InlineData("--help")]
    public async Task HelpFlags_EvenWithMissingRequiredOption_RenderHelpToStdoutAndReturnZero(string helpFlag)
    {
        var engine = new CommandEngine(new CommandRegistry().AddCommand<RequiredOptionCommand>());

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(stdout, stderr);

        var exitCode = await engine.InvokeAsync(["strict", helpFlag], options);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.Contains("--token", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DataAnnotationsAndIValidatableObject_ReturnExitCode2WithPreciseAttribution()
    {
        var engine = new CommandEngine(new CommandRegistry().AddCommand<RangeValidatedCommand>());

        // 1. DataAnnotations [Range] violation
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var options = TestFixtures.CreateInvocationOptions(stdout, stderr);
            var exitCode = await engine.InvokeAsync(["window", "--start", "5000", "--end", "10"], options);

            Assert.Equal(ExitCodes.UsageError, exitCode);
            Assert.Empty(stdout.ToString());
            var err = stderr.ToString();
            Assert.Contains("window", err, StringComparison.Ordinal);
            Assert.Contains("--start", err, StringComparison.Ordinal);
        }

        // 2. IValidatableObject cross-field violation (--start > --end)
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var options = TestFixtures.CreateInvocationOptions(stdout, stderr);
            var exitCode = await engine.InvokeAsync(["window", "--start", "50", "--end", "20"], options);

            Assert.Equal(ExitCodes.UsageError, exitCode);
            Assert.Empty(stdout.ToString());
            var err = stderr.ToString();
            Assert.Contains("window", err, StringComparison.Ordinal);
            Assert.Contains("--start", err, StringComparison.Ordinal);
            Assert.Contains("--end", err, StringComparison.Ordinal);
            Assert.Contains("Start must be less than or equal to End", err, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ExitCodes_ParseErrorUsageExceptionCancellationAndRuntimeErrorsMapAccurately()
    {
        var registry = new CommandRegistry()
            .AddCommand<RequiredOptionCommand>()
            .AddCommand<ErrorModesCommand>();
        var engine = new CommandEngine(registry);

        // Parse error (missing required option) -> 2
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await engine.InvokeAsync(["strict"], TestFixtures.CreateInvocationOptions(stdout, stderr));
            Assert.Equal(ExitCodes.UsageError, code);
            Assert.Empty(stdout.ToString());
            Assert.Contains("strict", stderr.ToString(), StringComparison.Ordinal);
        }

        // Type conversion failure -> 2
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await engine.InvokeAsync(["strict", "--token", "ok", "--port", "not-an-int"], TestFixtures.CreateInvocationOptions(stdout, stderr));
            Assert.Equal(ExitCodes.UsageError, code);
            Assert.Empty(stdout.ToString());
            Assert.Contains("--port", stderr.ToString(), StringComparison.Ordinal);
        }

        // CommandUsageException -> 2
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await engine.InvokeAsync(["err", "--mode", "usage"], TestFixtures.CreateInvocationOptions(stdout, stderr));
            Assert.Equal(ExitCodes.UsageError, code);
            Assert.Empty(stdout.ToString());
            Assert.Contains("--mode", stderr.ToString(), StringComparison.Ordinal);
        }

        // OperationCanceledException -> 130
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            var code = await engine.InvokeAsync(["err", "--mode", "ok"], TestFixtures.CreateInvocationOptions(stdout, stderr), cts.Token);
            Assert.Equal(ExitCodes.Cancelled, code);
            Assert.Empty(stdout.ToString());
        }

        // Unhandled runtime exception without --verbose -> 1, no stack trace
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await engine.InvokeAsync(["err", "--mode", "crash"], TestFixtures.CreateInvocationOptions(stdout, stderr));
            Assert.Equal(ExitCodes.RuntimeError, code);
            Assert.Empty(stdout.ToString());
            var err = stderr.ToString();
            Assert.Contains("Boom!", err, StringComparison.Ordinal);
            Assert.DoesNotContain("InvalidOperationException", err, StringComparison.Ordinal);
        }

        // Unhandled runtime exception WITH --verbose -> 1, includes full exception detail on stderr
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await engine.InvokeAsync(["err", "--mode", "crash", "--verbose"], TestFixtures.CreateInvocationOptions(stdout, stderr));
            Assert.Equal(ExitCodes.RuntimeError, code);
            Assert.Empty(stdout.ToString());
            Assert.Contains("InvalidOperationException", stderr.ToString(), StringComparison.Ordinal);
        }

        // Custom command exit code passthrough -> 42
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await engine.InvokeAsync(["err", "--mode", "custom"], TestFixtures.CreateInvocationOptions(stdout, stderr));
            Assert.Equal(42, code);
        }
    }

    [Fact]
    public async Task ProgrammaticCommand_SupportsHasOptionTryGetValuesUnmatchedTokensAndJsonPurity()
    {
        var registry = new CommandRegistry().AddCommand("run", cmd => cmd
            .WithDescription("Programmatic runner")
            .WithAliases("r")
            .WithAllowUnmatchedTokens()
            .AddOption<string>("-k|--key", "Lookup key")
            .AddArgument<string>(0, "script", "Script name", required: true)
            .WithHandler((ctx, _) =>
            {
                ctx.Output.WriteDiagnostic("diagnostic trace must stay on stderr");
                var hasShort = ctx.HasOption("-k");
                var hasLong = ctx.HasOption("--key");
                ctx.TryGetOptionValue<string>("-k", out var keyVal);
                ctx.TryGetArgumentValue<string>("script", out var scriptVal);

                ctx.Output.WriteJson(new
                {
                    HasShort = hasShort,
                    HasLong = hasLong,
                    Key = keyVal,
                    Script = scriptVal,
                    Unmatched = ctx.UnmatchedTokens,
                    Profile = ctx.ActiveProfile,
                    Verbose = ctx.IsVerbose,
                });

                return Task.FromResult(ExitCodes.Success);
            }));

        var engine = new CommandEngine(registry);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(stdout, stderr);

        var exitCode = await engine.InvokeAsync(
            ["r", "-k", "alpha", "--output", "json", "--profile", "ci", "--verbose", "build.sh", "--extra-flag", "val"],
            options);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains("diagnostic trace must stay on stderr", stderr.ToString(), StringComparison.Ordinal);

        // Stdout must parse strictly as pure JSON despite --verbose diagnostics
        using var doc = JsonDocument.Parse(stdout.ToString());
        Assert.True(doc.RootElement.GetProperty("hasShort").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("hasLong").GetBoolean());
        Assert.Equal("alpha", doc.RootElement.GetProperty("key").GetString());
        Assert.Equal("build.sh", doc.RootElement.GetProperty("script").GetString());
        Assert.Equal("ci", doc.RootElement.GetProperty("profile").GetString());
        Assert.True(doc.RootElement.GetProperty("verbose").GetBoolean());
        var unmatched = doc.RootElement.GetProperty("unmatched").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(["--extra-flag", "val"], unmatched);
    }

    [Fact]
    public async Task RootVersionHandler_SupportsJsonOutputFormat()
    {
        var engine = new CommandEngine(new CommandRegistry());
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var baseOpts = TestFixtures.CreateInvocationOptions(stdout, stderr);
        var options = new CommandInvocationOptions
        {
            Services = baseOpts.Services,
            Configuration = baseOpts.Configuration,
            Host = baseOpts.Host,
            Paths = baseOpts.Paths,
            StandardOutput = stdout,
            StandardError = stderr,
            GetEnvironmentVariable = baseOpts.GetEnvironmentVariable,
            VersionHandler = (ctx, _) =>
            {
                ctx.Output.WriteJson(new { Version = ctx.Host.Version, Api = ctx.Host.HostApiVersion.ToString() });
                return Task.FromResult(ExitCodes.Success);
            },
        };

        var exitCode = await engine.InvokeAsync(["--version", "--output", "json"], options);
        Assert.Equal(ExitCodes.Success, exitCode);
        using var doc = JsonDocument.Parse(stdout.ToString());
        Assert.Equal("0.1.0", doc.RootElement.GetProperty("version").GetString());
        Assert.Equal(DotRack.Abstractions.Host.HostApiVersion.CurrentVersionString, doc.RootElement.GetProperty("api").GetString());
    }

    [Fact]
    public async Task DependencyInjection_ActivatesCommandFromExistingServiceProvider()
    {
        var greetingService = new GreetingService("Hello from single DI container");
        var engine = new CommandEngine(new CommandRegistry().AddCommand<InjectedCommand>());

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(
            stdout,
            stderr,
            services => services.AddSingleton(greetingService));

        var exitCode = await engine.InvokeAsync(["greet"], options);
        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal($"Hello from single DI container{Environment.NewLine}", stdout.ToString());
    }

    [Fact]
    public async Task GlobalOutputBeforeShadowingSubcommand_CombinesBothCleanly()
    {
        var captured = new CurlCapture();
        var engine = new CommandEngine(new CommandRegistry().AddCommand<CurlCommand>());

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(stdout, stderr, s => s.AddSingleton(captured));

        var exitCode = await engine.InvokeAsync(
            ["--output", "json", "curl", "--output", "out.bin", "https://example.com"],
            options);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.Equal("out.bin", captured.OutputFile);
        Assert.Equal(OutputFormat.Json, captured.ObservedFormat);
    }

    [Fact]
    public async Task GroupOnlyParentCommand_WithUnknownOption_ReturnsExitCode2InsteadOfHelp()
    {
        var registry = new CommandRegistry()
            .AddCommand<ConfigGroupCommand>()
            .AddCommand<ConfigShowSubCommand>();
        var engine = new CommandEngine(registry);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(stdout, stderr);

        var exitCode = await engine.InvokeAsync(["config", "--does-not-exist"], options);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Empty(stdout.ToString());
        Assert.Contains("--does-not-exist", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeepNestedCommandTree_ExecutesLeafAndRendersIntermediateGroupHelp()
    {
        var registry = new CommandRegistry()
            .AddCommand<DeepRootCommand>()
            .AddCommand<DeepMidCommand>()
            .AddCommand<DeepLeafCommand>();
        var engine = new CommandEngine(registry);

        // Intermediate group renders help
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await engine.InvokeAsync(["org", "team"], TestFixtures.CreateInvocationOptions(stdout, stderr));
            Assert.Equal(ExitCodes.Success, code);
            Assert.Contains("invite", stdout.ToString(), StringComparison.Ordinal);
            Assert.Empty(stderr.ToString());
        }

        // Leaf executes with bound option
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await engine.InvokeAsync(
                ["org", "team", "invite", "--email", "dev@example.com"],
                TestFixtures.CreateInvocationOptions(stdout, stderr));
            Assert.Equal(ExitCodes.Success, code);
            Assert.Equal($"invited:dev@example.com{Environment.NewLine}", stdout.ToString());
        }

        // DataAnnotations [Required] without OptionAttribute.Required still fails with exit code 2 + attribution
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await engine.InvokeAsync(
                ["org", "team", "invite"],
                TestFixtures.CreateInvocationOptions(stdout, stderr));
            Assert.Equal(ExitCodes.UsageError, code);
            Assert.Empty(stdout.ToString());
            Assert.Contains("org team invite", stderr.ToString(), StringComparison.Ordinal);
            Assert.Contains("--email", stderr.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task InvalidEnumValueAndInFlightCancellation_MapToExitCodes2And130()
    {
        var captured = new TypedCommandCapture();
        var registry = new CommandRegistry()
            .AddCommand<TypedMatrixCommand>()
            .AddCommand<CancellingCommand>();
        var engine = new CommandEngine(registry);

        // Invalid enum -> exit code 2 with allowed values listed
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var options = TestFixtures.CreateInvocationOptions(stdout, stderr, s => s.AddSingleton(captured));
            var code = await engine.InvokeAsync(["matrix", "--mode", "invalid-mode"], options);
            Assert.Equal(ExitCodes.UsageError, code);
            Assert.Empty(stdout.ToString());
            var err = stderr.ToString();
            Assert.Contains("--mode", err, StringComparison.Ordinal);
            Assert.Contains("Debug", err, StringComparison.Ordinal);
            Assert.Contains("Release", err, StringComparison.Ordinal);
        }

        // OperationCanceledException thrown during execution -> exit code 130
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var options = TestFixtures.CreateInvocationOptions(stdout, stderr);
            var code = await engine.InvokeAsync(["cancel-me"], options);
            Assert.Equal(ExitCodes.Cancelled, code);
            Assert.Empty(stdout.ToString());
        }
    }

    [Fact]
    public async Task CollectionInterfaces_BindArrayListIListIReadOnlyListAndIEnumerable()
    {
        var capture = new CollectionInterfacesCapture();
        var engine = new CommandEngine(new CommandRegistry().AddCommand<CollectionInterfacesCommand>());

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(stdout, stderr, s => s.AddSingleton(capture));

        var code = await engine.InvokeAsync(
            ["cols", "-a", "x", "-a", "y", "-l", "1", "-l", "2", "-i", "m", "-r", "p", "-e", "q1", "-e", "q2"],
            options);

        Assert.Equal(ExitCodes.Success, code);
        Assert.Equal(["x", "y"], capture.ArrayVal);
        Assert.Equal([1, 2], capture.ListVal);
        Assert.Equal(["m"], capture.IListVal);
        Assert.Equal(["p"], capture.ReadOnlyListVal);
        Assert.Equal(["q1", "q2"], capture.EnumerableVal);
    }

    public enum BuildMode
    {
        Debug,
        Release,
    }

    private sealed class TypedCommandCapture
    {
        public TypedMatrixCommand? Command { get; set; }
    }

    [Command("matrix")]
    private sealed class TypedMatrixCommand(TypedCommandCapture capture) : CommandBase
    {
        [Option("--str")]
        public string? Text { get; set; }

        [Option("--flag")]
        public bool Flag { get; set; }

        [Option("--nullable-flag")]
        public bool? NullableFlag { get; set; }

        [Option("--int")]
        public int IntValue { get; set; }

        [Option("--long")]
        public long LongValue { get; set; }

        [Option("--double")]
        public double DoubleValue { get; set; }

        [Option("--decimal")]
        public decimal DecimalValue { get; set; }

        [Option("--mode")]
        public BuildMode Mode { get; set; }

        [Option("--guid")]
        public Guid Id { get; set; }

        [Option("--timeout")]
        public TimeSpan Timeout { get; set; }

        [Option("--when")]
        public DateTimeOffset When { get; set; }

        [Option("--uri")]
        public Uri? Endpoint { get; set; }

        [Option("--file")]
        public FileInfo? InputFile { get; set; }

        [Option("--dir")]
        public DirectoryInfo? WorkDir { get; set; }

        [Option("--nullable-int")]
        public int? NullableInt { get; set; }

        [Option("--retries")]
        public int DefaultRetries { get; set; } = 99;

        [Option("--nums")]
        public List<int> Numbers { get; set; } = [];

        [Argument(0, "first")]
        public string FirstArg { get; set; } = string.Empty;

        [Argument(1, "trailing")]
        public IReadOnlyList<string> TrailingArgs { get; set; } = [];

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            capture.Command = this;
            return Task.FromResult(ExitCodes.Success);
        }
    }

    private sealed class PackCommandCapture
    {
        public string? ProductVersion { get; set; }

        public string? FileVersion { get; set; }

        public string? SemanticVersion { get; set; }

        public bool Recursive { get; set; }

        public bool Quiet { get; set; }
    }

    [Command("pack")]
    private sealed class PackAliasesCommand(PackCommandCapture capture) : CommandBase
    {
        [Option("-pv | --product-version")]
        public string? ProductVersion { get; set; }

        [Option("-fv|--file-version")]
        public string? FileVersion { get; set; }

        [Option("-sv|--semantic-version")]
        public string? SemanticVersion { get; set; }

        [Option("-r|--recursive")]
        public bool Recursive { get; set; }

        [Option("-q|--quiet")]
        public bool Quiet { get; set; }

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            capture.ProductVersion = ProductVersion;
            capture.FileVersion = FileVersion;
            capture.SemanticVersion = SemanticVersion;
            capture.Recursive = Recursive;
            capture.Quiet = Quiet;
            return Task.FromResult(ExitCodes.Success);
        }
    }

    private sealed class CaseOptionCapture
    {
        public bool Overwrite { get; set; }

        public string? OutputFile { get; set; }

        public string? LowerUser { get; set; }

        public string? UpperUser { get; set; }
    }

    [Command("xfer")]
    private sealed class CaseOptionsCommand(CaseOptionCapture capture) : CommandBase
    {
        [Option("-o|--overwrite")]
        public bool Overwrite { get; set; }

        [Option("-O|--output-file")]
        public string? OutputFile { get; set; }

        [Option("-u|--user")]
        public string? LowerUser { get; set; }

        [Option("-U|--upper-user")]
        public string? UpperUser { get; set; }

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            capture.Overwrite = Overwrite;
            capture.OutputFile = OutputFile;
            capture.LowerUser = LowerUser;
            capture.UpperUser = UpperUser;
            return Task.FromResult(ExitCodes.Success);
        }
    }

    private sealed class CurlCapture
    {
        public IReadOnlyList<string> Headers { get; set; } = [];

        public string? OutputFile { get; set; }

        public string? Url { get; set; }

        public OutputFormat ObservedFormat { get; set; }
    }

    [Command("curl")]
    private sealed class CurlCommand(CurlCapture capture) : CommandBase
    {
        [Option("-H|--header")]
        public string[] Headers { get; set; } = [];

        [Option("-o|--output")]
        public string? OutputFile { get; set; }

        [Argument(0, "url", Required = true)]
        public string Url { get; set; } = string.Empty;

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            capture.Headers = Headers;
            capture.OutputFile = OutputFile;
            capture.Url = Url;
            capture.ObservedFormat = context.Format;
            return Task.FromResult(ExitCodes.Success);
        }
    }

    [Command("status")]
    private sealed class StatusCommand : CommandBase
    {
        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new { Status = "healthy" });
            }
            else
            {
                context.Output.WriteResultLine("healthy");
            }

            return Task.FromResult(ExitCodes.Success);
        }
    }

    [Command("config", Description = "Manage configuration")]
    private sealed class ConfigGroupCommand : CommandBase;

    [Command("show", Description = "Show config")]
    private sealed class ConfigShowSubCommand : CommandBase<ConfigGroupCommand>
    {
        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(ExitCodes.Success);
    }

    [Command("strict")]
    private sealed class RequiredOptionCommand : CommandBase
    {
        [Option("--token", Required = true)]
        public string Token { get; set; } = string.Empty;

        [Option("--port")]
        public int Port { get; set; } = 80;

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(ExitCodes.Success);
    }

    [Command("window")]
    private sealed class RangeValidatedCommand : CommandBase, IValidatableObject
    {
        [Option("--start")]
        [Range(1, 100)]
        public int Start { get; set; } = 1;

        [Option("--end")]
        [Range(1, 100)]
        public int End { get; set; } = 100;

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (Start > End)
            {
                yield return new ValidationResult(
                    "Start must be less than or equal to End.",
                    [nameof(Start), nameof(End)]);
            }
        }

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(ExitCodes.Success);
    }

    [Command("err")]
    private sealed class ErrorModesCommand : CommandBase
    {
        [Option("--mode", Required = true)]
        public string Mode { get; set; } = string.Empty;

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            return Mode switch
            {
                "usage" => throw new CommandUsageException("Invalid mode combination.", "err", "--mode"),
                "crash" => throw new InvalidOperationException("Boom!"),
                "custom" => Task.FromResult(42),
                _ => Task.FromResult(ExitCodes.Success),
            };
        }
    }

    private sealed class GreetingService(string message)
    {
        public string Message { get; } = message;
    }

    [Command("greet")]
    private sealed class InjectedCommand(GreetingService service) : CommandBase
    {
        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            context.Output.WriteResultLine(service.Message);
            return Task.FromResult(ExitCodes.Success);
        }
    }

    [Command("org", Description = "Organization commands")]
    private sealed class DeepRootCommand : CommandBase;

    [Command("team", Description = "Team commands")]
    private sealed class DeepMidCommand : CommandBase<DeepRootCommand>;

    [Command("invite", Description = "Invite member")]
    private sealed class DeepLeafCommand : CommandBase<DeepMidCommand>
    {
        [Option("--email")]
        [Required]
        public string? Email { get; set; }

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            context.Output.WriteResultLine($"invited:{Email}");
            return Task.FromResult(ExitCodes.Success);
        }
    }

    [Command("cancel-me")]
    private sealed class CancellingCommand : CommandBase
    {
        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            throw new OperationCanceledException("Simulated Ctrl+C cancellation");
        }
    }

    private sealed class CollectionInterfacesCapture
    {
        public string[] ArrayVal { get; set; } = [];

        public List<int> ListVal { get; set; } = [];

        public IList<string> IListVal { get; set; } = [];

        public IReadOnlyList<string> ReadOnlyListVal { get; set; } = [];

        public IEnumerable<string> EnumerableVal { get; set; } = [];
    }

    [Command("cols")]
    private sealed class CollectionInterfacesCommand(CollectionInterfacesCapture capture) : CommandBase
    {
        [Option("-a")]
        public string[] ArrayVal { get; set; } = [];

        [Option("-l")]
        public List<int> ListVal { get; set; } = [];

        [Option("-i")]
        public IList<string> IListVal { get; set; } = [];

        [Option("-r")]
        public IReadOnlyList<string> ReadOnlyListVal { get; set; } = [];

        [Option("-e")]
        public IEnumerable<string> EnumerableVal { get; set; } = [];

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            capture.ArrayVal = ArrayVal;
            capture.ListVal = ListVal;
            capture.IListVal = IListVal;
            capture.ReadOnlyListVal = ReadOnlyListVal;
            capture.EnumerableVal = EnumerableVal;
            return Task.FromResult(ExitCodes.Success);
        }
    }
}
