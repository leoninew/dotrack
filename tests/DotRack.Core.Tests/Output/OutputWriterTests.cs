using System.Text.Json;
using DotRack.Abstractions.Output;
using DotRack.Core.Output;
using Xunit;

namespace DotRack.Core.Tests.Output;

public sealed class OutputWriterTests
{
    [Fact]
    public void TextOutputWriter_StrictlySeparatesStdoutAndStderr()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var writer = OutputWriterFactory.Create(OutputFormat.Text, stdout, stderr);

        Assert.Equal(OutputFormat.Text, writer.Format);
        writer.WriteResult("hello ");
        writer.WriteResultLine("world");
        writer.WriteDiagnostic("diag-line");
        writer.WriteWarning("warn-line");
        writer.WriteError("err-line");

        Assert.Equal($"hello world{Environment.NewLine}", stdout.ToString());
        var errText = stderr.ToString();
        Assert.Contains("diag-line", errText, StringComparison.Ordinal);
        Assert.Contains("warn-line", errText, StringComparison.Ordinal);
        Assert.Contains("err-line", errText, StringComparison.Ordinal);
    }

    [Fact]
    public void JsonOutputWriter_KeepsStdoutPureJsonWhileDiagnosticsGoToStderr()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var writer = OutputWriterFactory.Create(OutputFormat.Json, stdout, stderr);

        Assert.Equal(OutputFormat.Json, writer.Format);
        writer.WriteDiagnostic("loading...");
        writer.WriteWarning("deprecated flag");
        writer.WriteJson(new { Status = "ok", Count = 3, Format = OutputFormat.Json });
        writer.WriteError("non-fatal notice");

        var rawStdout = stdout.ToString();
        using var doc = JsonDocument.Parse(rawStdout);
        Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal(3, doc.RootElement.GetProperty("count").GetInt32());
        Assert.Equal("json", doc.RootElement.GetProperty("format").GetString());

        var rawStderr = stderr.ToString();
        Assert.Contains("loading...", rawStderr, StringComparison.Ordinal);
        Assert.Contains("deprecated flag", rawStderr, StringComparison.Ordinal);
        Assert.Contains("non-fatal notice", rawStderr, StringComparison.Ordinal);
    }
}
