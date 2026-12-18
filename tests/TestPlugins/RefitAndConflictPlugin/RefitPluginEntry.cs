using System.Net;
using Dotrack.Abstractions.Commands;
using Dotrack.Abstractions.Output;
using Dotrack.Abstractions.Plugins;
using Newtonsoft.Json;
using Refit;

namespace Dotrack.TestPlugins.RefitAndConflict;

public interface IEchoApi
{
    [Get("/echo/{message}")]
    Task<string> EchoAsync(string message, CancellationToken cancellationToken = default);
}

[PluginMetadata("Dotrack.TestPlugins.RefitAndConflict", DisplayName = "Refit And Conflict Plugin")]
public sealed class RefitPluginEntry : IDotrackPlugin
{
    public void Configure(IPluginBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddCommand<RefitEchoCommand>();
    }
}

[Command("refit-echo", Aliases = ["recho"], Description = "Execute a Refit client call and serialize with Newtonsoft.Json.")]
public sealed class RefitEchoCommand : CommandBase
{
    [Argument(0, "message", Description = "Message to echo.")]
    public string Message { get; set; } = "ping";

    public override async Task<int> ExecuteAsync(ICommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        using var handler = new LoopbackEchoHandler();
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://loopback.dotrack.local"),
        };

        var api = RestService.For<IEchoApi>(httpClient);
        var echoed = await api.EchoAsync(Message, cancellationToken).ConfigureAwait(false);
        var serialized = JsonConvert.SerializeObject(new
        {
            echoed,
            newtonsoftVersion = typeof(JsonConvert).Assembly.GetName().Version?.ToString(),
            refitVersion = typeof(RestService).Assembly.GetName().Version?.ToString(),
        });

        if (context.Format == OutputFormat.Json)
        {
            context.Output.WriteResultLine(serialized);
        }
        else
        {
            context.Output.WriteResultLine(echoed);
        }

        return ExitCodes.Success;
    }

    private sealed class LoopbackEchoHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var payload = request.RequestUri?.AbsolutePath ?? string.Empty;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"echo:{payload}"),
            };
            return Task.FromResult(response);
        }
    }
}
