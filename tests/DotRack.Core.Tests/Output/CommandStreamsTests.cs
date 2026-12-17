using System.Text;
using DotRack.Abstractions.Commands;
using DotRack.Abstractions.Output;
using DotRack.Core.Hosting;
using DotRack.Core.Output;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DotRack.Core.Tests.Output;

public sealed class CommandStreamsTests
{
    [Fact]
    public void InjectedCommandStreams_BinaryRoundTrip_PreservesNullAndNonUtf8BytesWithoutClosingCallerStreams()
    {
        byte[] binaryPayload = [0x00, 0x01, 0x7F, 0x80, 0xFE, 0xFF, 0x42, 0x00, 0x99];
        using var input = new MemoryStream(binaryPayload);
        using var output = new MemoryStream();
        using var error = new MemoryStream();

        var streams = new InjectedCommandStreams(
            inputStream: input,
            outputStream: output,
            errorStream: error);

        Assert.True(streams.IsInputRedirected);
        Assert.True(streams.IsOutputRedirected);
        Assert.True(streams.IsErrorRedirected);

        using (var inStream = streams.OpenStandardInput())
        using (var outStream = streams.OpenStandardOutput())
        using (var errStream = streams.OpenStandardError())
        {
            inStream.CopyTo(outStream);
            errStream.Write([0xDE, 0xAD, 0xBE, 0xEF]);
        }

        // Underlying streams must remain open for caller inspection.
        Assert.True(input.CanRead);
        Assert.True(output.CanWrite);
        Assert.True(error.CanWrite);
        Assert.Equal(binaryPayload, output.ToArray());
        Assert.Equal([0xDE, 0xAD, 0xBE, 0xEF], error.ToArray());
    }

    [Fact]
    public void InjectedCommandStreams_TextWriterFallbackBridge_HandlesSplitMultiByteUtf8WithoutTouchingConsole()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var stdin = new StringReader("hello from stdin\n");

        var streams = new InjectedCommandStreams(
            standardInput: stdin,
            fallbackOutputWriter: stdout,
            fallbackErrorWriter: stderr);

        Assert.Equal("hello from stdin", streams.StandardInput.ReadLine());

        var utf8Bytes = Encoding.UTF8.GetBytes("命令行镜像-OK");
        using (var outStream = streams.OpenStandardOutput())
        {
            // Write 1 byte at a time to verify stateful UTF-8 decoding across chunk boundaries.
            for (var i = 0; i < utf8Bytes.Length; i++)
            {
                outStream.Write(utf8Bytes, i, 1);
            }
        }

        using (var errStream = streams.OpenStandardError())
        {
            errStream.Write(Encoding.UTF8.GetBytes("diag-line"));
        }

        Assert.Equal("命令行镜像-OK", stdout.ToString());
        Assert.Equal("diag-line", stderr.ToString());
    }

    [Fact]
    public void OutputWriters_Flush_FlushesBothStandardOutputAndStandardError()
    {
        var outFlushes = 0;
        var errFlushes = 0;
        using var stdout = new CountingFlushStringWriter(() => outFlushes++);
        using var stderr = new CountingFlushStringWriter(() => errFlushes++);

        var textWriter = new TextOutputWriter(stdout, stderr);
        textWriter.WriteResultLine("hello");
        textWriter.Flush();
        Assert.Equal(1, outFlushes);
        Assert.Equal(1, errFlushes);

        var jsonWriter = new JsonOutputWriter(stdout, stderr);
        jsonWriter.WriteJson(new { ok = true });
        jsonWriter.Flush();
        Assert.Equal(2, outFlushes);
        Assert.Equal(2, errFlushes);
    }

    [Fact]
    public async Task HostBuilder_UseStandardStreamsAndInput_WiresCommandContextAndDi()
    {
        var tempHome = Path.Combine(Path.GetTempPath(), $"dotrack-streams-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempHome);

        try
        {
            byte[] payload = [0x00, 0xFF, 0x10, 0x20];
            using var inMem = new MemoryStream(payload);
            using var outMem = new MemoryStream();
            using var errMem = new MemoryStream();
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            var streams = new InjectedCommandStreams(
                inputStream: inMem,
                outputStream: outMem,
                errorStream: errMem);

            var exitCode = await new DotRackHostBuilder()
                .UseHomeDirectory(tempHome)
                .UseEnvironmentVariables(new Dictionary<string, string?>())
                .UseStandardOutput(stdout)
                .UseStandardError(stderr)
                .UseStandardStreams(streams)
                .AddCommand<BinaryEchoCommand>()
                .RunAsync(["bin-echo"]);

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.Equal(payload, outMem.ToArray());
            Assert.Equal("copied:4"u8.ToArray(), errMem.ToArray());
        }
        finally
        {
            if (Directory.Exists(tempHome))
            {
                Directory.Delete(tempHome, recursive: true);
            }
        }
    }

    [Command("bin-echo", Description = "Copies raw stdin bytes to raw stdout.")]
    private sealed class BinaryEchoCommand(ICommandStreams injectedStreams) : CommandBase
    {
        public override async Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
        {
            Assert.Same(injectedStreams, context.Streams);
            Assert.Same(injectedStreams, context.Services.GetRequiredService<ICommandStreams>());

            context.Output.Flush();

            await using var input = context.Streams.OpenStandardInput();
            await using var output = context.Streams.OpenStandardOutput();
            await using var error = context.Streams.OpenStandardError();

            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer, cancellationToken);
            var bytes = buffer.ToArray();
            await output.WriteAsync(bytes, cancellationToken);
            await error.WriteAsync(Encoding.UTF8.GetBytes($"copied:{bytes.Length}"), cancellationToken);
            return ExitCodes.Success;
        }
    }

    private sealed class CountingFlushStringWriter(Action onFlush) : StringWriter
    {
        public override void Flush()
        {
            base.Flush();
            onFlush();
        }
    }
}
