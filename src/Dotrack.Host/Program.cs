namespace Dotrack.Host;

/// <summary>
/// Thin entry point for the <c>dotrack</c> dotnet global tool.
/// </summary>
public static class Program
{
    /// <summary>
    /// Runs the Dotrack CLI host and propagates the command exit code to the operating system.
    /// </summary>
    public static async Task<int> Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        using var signalBridge = SignalCancellationBridge.CreateForProcess();
        return await DotrackApplication
            .RunAsync(args, cancellationToken: signalBridge.Token)
            .ConfigureAwait(false);
    }
}
