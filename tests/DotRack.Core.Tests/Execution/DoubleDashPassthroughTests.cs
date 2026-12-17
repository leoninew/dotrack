using System.Text.Json;
using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Core.Commands;
using DotRack.Core.Execution;
using DotRack.Core.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DotRack.Core.Tests.Execution;

public sealed class DoubleDashPassthroughTests
{
    [Fact]
    public async Task DoubleDash_AllowUnmatchedTokens_PassesHostReservedFlagsAndNestedDoubleDashVerbatim()
    {
        var capture = new PassthroughCapture();
        var registry = new CommandRegistry().AddCommand<UnmatchedExecCommand>();
        var engine = new CommandEngine(registry);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(stdout, stderr, s => s.AddSingleton(capture));

        string[] forwarded =
        [
            "kubectl",
            "get",
            "pods",
            "--output",
            "yaml",
            "--help",
            "-h",
            "--version",
            "--profile",
            "remote-prof",
            "--verbose",
            "--no-plugin",
            "--unknown-flag",
            "val",
            "--",
            "nested-arg",
        ];

        var args = new List<string> { "exec", "--output", "json", "-t", "env-a", "--" };
        args.AddRange(forwarded);

        var exitCode = await engine.InvokeAsync(args, options);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.Equal("env-a", capture.Target);
        Assert.Equal(OutputFormat.Json, capture.Format);
        Assert.Equal(forwarded, capture.Tokens);
    }

    [Fact]
    public async Task DoubleDash_VariadicPositionalArgument_BindsAllForwardedTokensVerbatim()
    {
        var capture = new PassthroughCapture();
        var registry = new CommandRegistry().AddCommand<VariadicExecCommand>();
        var engine = new CommandEngine(registry);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var options = TestFixtures.CreateInvocationOptions(stdout, stderr, s => s.AddSingleton(capture));

        string[] forwarded =
        [
            "git",
            "checkout",
            "--help",
            "-h",
            "--output",
            "yaml",
            "--",
            "README.md",
        ];

        var args = new List<string> { "run", "-t", "env-b", "--" };
        args.AddRange(forwarded);

        var exitCode = await engine.InvokeAsync(args, options);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.Equal("env-b", capture.Target);
        Assert.Equal(OutputFormat.Text, capture.Format);
        Assert.Equal(forwarded, capture.Tokens);
    }

    [Fact]
    public async Task DoubleDash_EdgeCases_GlobalOptionBeforeCommandAndTrailingEmptyDoubleDash()
    {
        var capture = new PassthroughCapture();
        var registry = new CommandRegistry().AddCommand<UnmatchedExecCommand>();
        var engine = new CommandEngine(registry);

        // 1. Global --output json before subcommand, followed by -- and -h
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var options = TestFixtures.CreateInvocationOptions(stdout, stderr, s => s.AddSingleton(capture));
            var exitCode = await engine.InvokeAsync(["--output", "json", "exec", "-t", "env-d", "--", "-h"], options);

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.Empty(stderr.ToString());
            Assert.Equal("env-d", capture.Target);
            Assert.Equal(OutputFormat.Json, capture.Format);
            Assert.Equal(["-h"], capture.Tokens);
        }

        // 2. Trailing empty -- produces empty unmatched tokens with exit 0.
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var options = TestFixtures.CreateInvocationOptions(stdout, stderr, s => s.AddSingleton(capture));
            var exitCode = await engine.InvokeAsync(["exec", "-t", "env-e", "--"], options);

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.Empty(stderr.ToString());
            Assert.Equal("env-e", capture.Target);
            Assert.Empty(capture.Tokens);
        }
    }

    [Fact]
    public async Task HostBuilder_DoubleDashAfterCommand_DoesNotTriggerStage0NoPluginOrHelp()
    {
        var tempHome = Path.Combine(Path.GetTempPath(), $"dotrack-dd-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempHome);

        try
        {
            var hookInvoked = false;
            var capture = new PassthroughCapture();
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            var exitCode = await new DotRackHostBuilder()
                .UseHomeDirectory(tempHome)
                .UseEnvironmentVariables(new Dictionary<string, string?>())
                .UseStandardOutput(stdout)
                .UseStandardError(stderr)
                .ConfigureServices((services, _) => services.AddSingleton(capture))
                .AddCommand<UnmatchedExecCommand>()
                .AddPluginBootstrapHook(_ => hookInvoked = true)
                .RunAsync(["exec", "-t", "env-c", "--", "--no-plugin", "--help", "--output", "yaml"]);

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.True(hookInvoked, "--no-plugin after '--' must not disable plugin bootstrap.");
            Assert.Equal("env-c", capture.Target);
            Assert.Equal(["--no-plugin", "--help", "--output", "yaml"], capture.Tokens);
        }
        finally
        {
            if (Directory.Exists(tempHome))
            {
                Directory.Delete(tempHome, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(42)]
    [InlineData(127)]
    [InlineData(255)]
    public async Task HostBuilder_CustomNonStandardExitCodes_PropagateExactValue(int expectedExitCode)
    {
        var tempHome = Path.Combine(Path.GetTempPath(), $"dotrack-exit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempHome);

        try
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            var exitCode = await new DotRackHostBuilder()
                .UseHomeDirectory(tempHome)
                .UseEnvironmentVariables(new Dictionary<string, string?>())
                .UseStandardOutput(stdout)
                .UseStandardError(stderr)
                .AddCommand<ExitCodeEchoCommand>()
                .RunAsync(["exit-with", expectedExitCode.ToString()]);

            Assert.Equal(expectedExitCode, exitCode);
        }
        finally
        {
            if (Directory.Exists(tempHome))
            {
                Directory.Delete(tempHome, recursive: true);
            }
        }
    }

    [Fact]
    public async Task HostBuilder_LoggingLevelConfiguration_ControlsStderrWithoutPollutingStdoutJson()
    {
        var tempHome = Path.Combine(Path.GetTempPath(), $"dotrack-log-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempHome);

        try
        {
            // 1. Default level is Warning -> Information is suppressed.
            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var exitCode = await new DotRackHostBuilder()
                    .UseHomeDirectory(tempHome)
                    .UseEnvironmentVariables(new Dictionary<string, string?>())
                    .UseStandardOutput(stdout)
                    .UseStandardError(stderr)
                    .AddCommand<LoggingProbeCommand>()
                    .RunAsync(["log-probe", "--output", "json"]);

                Assert.Equal(ExitCodes.Success, exitCode);
                using var doc = JsonDocument.Parse(stdout.ToString());
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.DoesNotContain("info-msg", stderr.ToString(), StringComparison.Ordinal);
                Assert.Contains("warn-msg", stderr.ToString(), StringComparison.Ordinal);
            }

            // 2. DOTRACK_LOGGING__LEVEL=Information enables Information on stderr, stdout stays clean JSON.
            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var exitCode = await new DotRackHostBuilder()
                    .UseHomeDirectory(tempHome)
                    .UseEnvironmentVariables(new Dictionary<string, string?>
                    {
                        ["DOTRACK_LOGGING__LEVEL"] = "Information",
                    })
                    .UseStandardOutput(stdout)
                    .UseStandardError(stderr)
                    .AddCommand<LoggingProbeCommand>()
                    .RunAsync(["log-probe", "--output", "json"]);

                Assert.Equal(ExitCodes.Success, exitCode);
                using var doc = JsonDocument.Parse(stdout.ToString());
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Contains("info-msg", stderr.ToString(), StringComparison.Ordinal);
                Assert.DoesNotContain("trace-msg", stderr.ToString(), StringComparison.Ordinal);
            }

            // 3. --verbose upgrades Error to Debug, and preserves Trace when explicitly configured.
            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var exitCode = await new DotRackHostBuilder()
                    .UseHomeDirectory(tempHome)
                    .UseEnvironmentVariables(new Dictionary<string, string?>
                    {
                        ["DOTRACK_LOGGING__LEVEL"] = "Trace",
                    })
                    .UseStandardOutput(stdout)
                    .UseStandardError(stderr)
                    .AddCommand<LoggingProbeCommand>()
                    .RunAsync(["log-probe", "--verbose"]);

                Assert.Equal(ExitCodes.Success, exitCode);
                Assert.Contains("trace-msg", stderr.ToString(), StringComparison.Ordinal);
                Assert.Contains("debug-msg", stderr.ToString(), StringComparison.Ordinal);
            }

            // 4. Invalid logging:level returns UsageError (2).
            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var exitCode = await new DotRackHostBuilder()
                    .UseHomeDirectory(tempHome)
                    .UseEnvironmentVariables(new Dictionary<string, string?>
                    {
                        ["DOTRACK_LOGGING__LEVEL"] = "noisy",
                    })
                    .UseStandardOutput(stdout)
                    .UseStandardError(stderr)
                    .AddCommand<LoggingProbeCommand>()
                    .RunAsync(["log-probe"]);

                Assert.Equal(ExitCodes.UsageError, exitCode);
                Assert.Empty(stdout.ToString());
                Assert.Contains("logging:level", stderr.ToString(), StringComparison.Ordinal);
            }
        }
        finally
        {
            if (Directory.Exists(tempHome))
            {
                Directory.Delete(tempHome, recursive: true);
            }
        }
    }

    private sealed class PassthroughCapture
    {
        public string? Target { get; set; }

        public OutputFormat Format { get; set; }

        public IReadOnlyList<string> Tokens { get; set; } = [];
    }

    [Command("exec", Description = "Executes forwarded tokens via UnmatchedTokens.", AllowUnmatchedTokens = true)]
    private sealed class UnmatchedExecCommand(PassthroughCapture capture) : CommandBase
    {
        [Option("-t|--target", Description = "Target environment.")]
        public string? Target { get; set; }

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            capture.Target = Target;
            capture.Format = context.Format;
            capture.Tokens = context.UnmatchedTokens;
            return Task.FromResult(ExitCodes.Success);
        }
    }

    [Command("run", Description = "Executes forwarded tokens via variadic positional argument.")]
    private sealed class VariadicExecCommand(PassthroughCapture capture) : CommandBase
    {
        [Option("-t|--target", Description = "Target environment.")]
        public string? Target { get; set; }

        [Argument(0, "command", Description = "Forwarded command and arguments.")]
        public string[] Command { get; set; } = [];

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            capture.Target = Target;
            capture.Format = context.Format;
            capture.Tokens = Command;
            return Task.FromResult(ExitCodes.Success);
        }
    }

    [Command("exit-with", Description = "Returns the specified exit code.")]
    private sealed class ExitCodeEchoCommand : CommandBase
    {
        [Argument(0, "code", Required = true)]
        public int Code { get; set; }

        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(Code);
    }

    [Command("log-probe", Description = "Emits log messages at multiple levels.")]
    private sealed class LoggingProbeCommand(ILogger<LoggingProbeCommand> logger) : CommandBase
    {
        public override Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            logger.LogTrace("trace-msg");
            logger.LogDebug("debug-msg");
            logger.LogInformation("info-msg");
            logger.LogWarning("warn-msg");

            if (context.Format == OutputFormat.Json)
            {
                context.Output.WriteJson(new { ok = true });
            }
            else
            {
                context.Output.WriteResultLine("ok");
            }

            return Task.FromResult(ExitCodes.Success);
        }
    }
}
