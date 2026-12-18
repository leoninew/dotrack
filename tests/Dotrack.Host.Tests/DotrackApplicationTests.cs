using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Host;
using Dotrack.Host;
using Dotrack.Plugins;
using Xunit;

namespace Dotrack.Host.Tests;

public sealed class DotrackApplicationTests : IDisposable
{
    private readonly string _tempHome;

    public DotrackApplicationTests()
    {
        _tempHome = Path.Combine(Path.GetTempPath(), $"dotrack-app-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempHome);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempHome))
        {
            Directory.Delete(_tempHome, recursive: true);
        }
    }

    [Fact]
    public async Task Stage0NoPlugin_CliFlagAndEnvVars_CompletelyBypassPluginRuntime()
    {
        var probe = new ProbePluginRuntime();

        // 1. Normal run invokes IPluginRuntime once and registers Stage 1 placeholder in --help
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await DotrackApplication.RunAsync(
                ["--help"],
                pluginRuntime: probe,
                standardOutput: stdout,
                standardError: stderr,
                environmentVariables: new Dictionary<string, string?> { ["DOTRACK_HOME"] = _tempHome });

            Assert.Equal(ExitCodes.Success, code);
            Assert.Equal(1, probe.InitializeCount);
            Assert.Contains("sample-plugin", stdout.ToString(), StringComparison.Ordinal);
        }

        // 2. CLI --no-plugin -> 0 calls to IPluginRuntime
        probe.Reset();
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await DotrackApplication.RunAsync(
                ["--no-plugin", "version"],
                pluginRuntime: probe,
                standardOutput: stdout,
                standardError: stderr,
                environmentVariables: new Dictionary<string, string?> { ["DOTRACK_HOME"] = _tempHome });

            Assert.Equal(ExitCodes.Success, code);
            Assert.Equal(0, probe.InitializeCount);
        }

        // 3. Env DOTRACK_NO_PLUGIN=1 -> 0 calls to IPluginRuntime
        probe.Reset();
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await DotrackApplication.RunAsync(
                ["version"],
                pluginRuntime: probe,
                standardOutput: stdout,
                standardError: stderr,
                environmentVariables: new Dictionary<string, string?>
                {
                    ["DOTRACK_HOME"] = _tempHome,
                    ["DOTRACK_NO_PLUGIN"] = "1",
                });

            Assert.Equal(ExitCodes.Success, code);
            Assert.Equal(0, probe.InitializeCount);
        }

        // 4. Env DOTRACK_NO_PLUGIN=true -> 0 calls to IPluginRuntime
        probe.Reset();
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await DotrackApplication.RunAsync(
                ["version"],
                pluginRuntime: probe,
                standardOutput: stdout,
                standardError: stderr,
                environmentVariables: new Dictionary<string, string?>
                {
                    ["DOTRACK_HOME"] = _tempHome,
                    ["DOTRACK_NO_PLUGIN"] = "true",
                });

            Assert.Equal(ExitCodes.Success, code);
            Assert.Equal(0, probe.InitializeCount);
        }
    }

    [Fact]
    public async Task SignalCancellationBridge_PropagatesCancellationAndMapsToExitCode130()
    {
        // Safe live signal bridge attach + dispose lifecycle
        using (var processBridge = SignalCancellationBridge.CreateForProcess())
        {
            Assert.False(processBridge.IsCancellationRequested);
        }

        // Pre-cancelled token returns 130
        using (var isolated = SignalCancellationBridge.CreateIsolated())
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            isolated.TriggerCancel();
            Assert.True(isolated.IsCancellationRequested);

            var code = await DotrackApplication.RunAsync(
                ["version"],
                standardOutput: stdout,
                standardError: stderr,
                environmentVariables: new Dictionary<string, string?> { ["DOTRACK_HOME"] = _tempHome },
                cancellationToken: isolated.Token);

            Assert.Equal(ExitCodes.Cancelled, code);
            Assert.Empty(stdout.ToString());
        }

        // In-flight cancellation during async command execution returns 130
        using (var isolated = SignalCancellationBridge.CreateIsolated())
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            var code = await DotrackApplication.RunAsync(
                ["wait-cancel"],
                standardOutput: stdout,
                standardError: stderr,
                environmentVariables: new Dictionary<string, string?> { ["DOTRACK_HOME"] = _tempHome },
                configureBuilder: builder => builder.AddCommand("wait-cancel", cmd => cmd.WithHandler(async (_, ct) =>
                {
                    isolated.TriggerCancel();
                    await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                    return ExitCodes.Success;
                })),
                cancellationToken: isolated.Token);

            Assert.Equal(ExitCodes.Cancelled, code);
            Assert.Empty(stdout.ToString());
        }
    }

    private sealed class ProbePluginRuntime : IPluginRuntime
    {
        public int InitializeCount { get; private set; }

        public ICommandIndexProvider CommandIndex { get; } = new StaticIndexProvider();

        public void Reset() => InitializeCount = 0;

        public void Initialize(PluginInitializationContext context)
        {
            InitializeCount++;
            foreach (var entry in CommandIndex.GetEntries(context.Paths))
            {
                context.RegisterPlaceholderCommand(entry);
            }
        }

        private sealed class StaticIndexProvider : ICommandIndexProvider
        {
            public IReadOnlyList<CommandIndexEntry> GetEntries(IHostPaths paths) =>
            [
                new CommandIndexEntry("sample-plugin", "Acme.Sample", "Sample indexed plugin command"),
            ];
        }
    }
}
