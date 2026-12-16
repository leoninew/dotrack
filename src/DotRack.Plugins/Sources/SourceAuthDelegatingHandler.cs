using System.Net.Http.Headers;
using System.Text;

namespace DotRack.Plugins.Sources;

/// <summary>
/// HTTP <see cref="DelegatingHandler"/> injecting API Key (<c>X-NuGet-ApiKey</c> or custom header),
/// Bearer token (<c>Authorization: Bearer ...</c>), or Basic authentication headers onto NuGet client requests.
/// </summary>
public sealed class SourceAuthDelegatingHandler : DelegatingHandler
{
    private readonly ResolvedSourceCredential _credential;

    /// <summary>
    /// Initializes a new instance of the <see cref="SourceAuthDelegatingHandler"/> class.
    /// </summary>
    public SourceAuthDelegatingHandler(ResolvedSourceCredential credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        _credential = credential;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SourceAuthDelegatingHandler"/> class with an explicit inner handler.
    /// </summary>
    public SourceAuthDelegatingHandler(ResolvedSourceCredential credential, HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
        ArgumentNullException.ThrowIfNull(credential);
        _credential = credential;
    }

    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ApplyAuthentication(request, _credential);
        return base.SendAsync(request, cancellationToken);
    }

    internal static void ApplyAuthentication(HttpRequestMessage request, ResolvedSourceCredential credential)
    {
        switch (credential.AuthType)
        {
            case PluginSourceAuthType.ApiKey:
                var headerName = string.IsNullOrWhiteSpace(credential.ApiKeyHeaderName)
                    ? PluginSourceEntry.DefaultApiKeyHeaderName
                    : credential.ApiKeyHeaderName.Trim();
                request.Headers.Remove(headerName);
                request.Headers.TryAddWithoutValidation(headerName, credential.Secret);
                break;

            case PluginSourceAuthType.Bearer:
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.Secret);
                break;

            case PluginSourceAuthType.Basic:
                if (request.Headers.Authorization is null)
                {
                    var raw = $"{credential.Username ?? string.Empty}:{credential.Secret}";
                    var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
                    request.Headers.Authorization = new AuthenticationHeaderValue("Basic", encoded);
                }

                break;

            case PluginSourceAuthType.None:
            default:
                break;
        }
    }
}
