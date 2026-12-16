using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace DotRack.Plugins.Tests.NuGet;

/// <summary>
/// Lightweight, zero-dependency, cross-platform loopback HTTP/1.1 NuGet V3 server (<c>index.json</c> +
/// <c>PackageBaseAddress/3.0.0</c>) built on <see cref="TcpListener"/> for deterministic private-feed integration tests.
/// Supports Basic/PAT, API Key (default or custom header), and Bearer Token authentication with configurable 401/403 responses.
/// </summary>
public sealed class LoopbackNuGetV3Server : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte[]>> _packages =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Func<IReadOnlyDictionary<string, string>, AuthCheckResult>? _authValidator;
    private int _requestCount;

    public LoopbackNuGetV3Server(Func<IReadOnlyDictionary<string, string>, AuthCheckResult>? authValidator = null)
    {
        _authValidator = authValidator;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        var endpoint = (IPEndPoint)_listener.LocalEndpoint;
        Port = endpoint.Port;
        BaseUrl = $"http://127.0.0.1:{Port}";
        ServiceIndexUrl = $"{BaseUrl}/v3/index.json";
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public int Port { get; }

    public string BaseUrl { get; }

    public string ServiceIndexUrl { get; }

    public int RequestCount => Volatile.Read(ref _requestCount);

    public void PublishPackage(string packageId, string version, string nupkgPath)
    {
        var bytes = File.ReadAllBytes(nupkgPath);
        var versions = _packages.GetOrAdd(
            packageId.ToLowerInvariant(),
            static _ => new ConcurrentDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase));
        versions[version.ToLowerInvariant()] = bytes;
    }

    public static Func<IReadOnlyDictionary<string, string>, AuthCheckResult> RequireBasic(
        string expectedUsername,
        string expectedPassword,
        int wrongSecretStatusCode = 401)
    {
        var expectedToken = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{expectedUsername}:{expectedPassword}"));
        return headers =>
        {
            if (!headers.TryGetValue("Authorization", out var authHeader) ||
                !authHeader.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            {
                return AuthCheckResult.Fail(401, "Unauthorized");
            }

            var actual = authHeader["Basic ".Length..].Trim();
            return string.Equals(actual, expectedToken, StringComparison.Ordinal)
                ? AuthCheckResult.Ok
                : AuthCheckResult.Fail(wrongSecretStatusCode, wrongSecretStatusCode == 403 ? "Forbidden" : "Unauthorized");
        };
    }

    public static Func<IReadOnlyDictionary<string, string>, AuthCheckResult> RequireApiKey(
        string expectedApiKey,
        string headerName = "X-NuGet-ApiKey",
        int wrongSecretStatusCode = 403)
    {
        return headers =>
        {
            if (!headers.TryGetValue(headerName, out var provided) || string.IsNullOrWhiteSpace(provided))
            {
                return AuthCheckResult.Fail(401, "Unauthorized");
            }

            return string.Equals(provided.Trim(), expectedApiKey, StringComparison.Ordinal)
                ? AuthCheckResult.Ok
                : AuthCheckResult.Fail(wrongSecretStatusCode, wrongSecretStatusCode == 403 ? "Forbidden" : "Unauthorized");
        };
    }

    public static Func<IReadOnlyDictionary<string, string>, AuthCheckResult> RequireBearer(
        string expectedToken,
        int wrongSecretStatusCode = 403)
    {
        return headers =>
        {
            if (!headers.TryGetValue("Authorization", out var authHeader) ||
                !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return AuthCheckResult.Fail(401, "Unauthorized");
            }

            var actual = authHeader["Bearer ".Length..].Trim();
            return string.Equals(actual, expectedToken, StringComparison.Ordinal)
                ? AuthCheckResult.Ok
                : AuthCheckResult.Fail(wrongSecretStatusCode, wrongSecretStatusCode == 403 ? "Forbidden" : "Unauthorized");
        };
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        try
        {
            await _acceptLoop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected during shutdown.
        }
        catch (SocketException)
        {
            // Expected when listener stops.
        }
        finally
        {
            _cts.Dispose();
        }
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            _ = Task.Run(() => HandleClientAsync(client, cancellationToken), cancellationToken);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);

                var requestLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(requestLine))
                {
                    return;
                }

                var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    await WriteResponseAsync(stream, 400, "Bad Request", "text/plain", Encoding.UTF8.GetBytes("Bad Request"), null, cancellationToken).ConfigureAwait(false);
                    return;
                }

                var rawTarget = parts[1];
                var path = rawTarget.Split('?', 2)[0];

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                while (true)
                {
                    var headerLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(headerLine))
                    {
                        break;
                    }

                    var colon = headerLine.IndexOf(':', StringComparison.Ordinal);
                    if (colon > 0)
                    {
                        var key = headerLine[..colon].Trim();
                        var val = headerLine[(colon + 1)..].Trim();
                        headers[key] = val;
                    }
                }

                Interlocked.Increment(ref _requestCount);

                if (_authValidator is not null)
                {
                    var authResult = _authValidator(headers);
                    if (!authResult.IsAuthorized)
                    {
                        var extra = authResult.StatusCode == 401
                            ? "WWW-Authenticate: Basic realm=\"DotRackTestFeed\"\r\n"
                            : null;
                        await WriteResponseAsync(
                            stream,
                            authResult.StatusCode,
                            authResult.ReasonPhrase,
                            "text/plain",
                            Encoding.UTF8.GetBytes(authResult.ReasonPhrase),
                            extra,
                            cancellationToken).ConfigureAwait(false);
                        return;
                    }
                }

                if (string.Equals(path, "/v3/index.json", StringComparison.OrdinalIgnoreCase))
                {
                    var indexJson = JsonSerializer.Serialize(new
                    {
                        version = "3.0.0",
                        resources = new object[]
                        {
                            new Dictionary<string, string>
                            {
                                ["@id"] = $"{BaseUrl}/v3-flatcontainer/",
                                ["@type"] = "PackageBaseAddress/3.0.0",
                            },
                        },
                    });
                    await WriteResponseAsync(stream, 200, "OK", "application/json", Encoding.UTF8.GetBytes(indexJson), null, cancellationToken).ConfigureAwait(false);
                    return;
                }

                const string flatPrefix = "/v3-flatcontainer/";
                if (path.StartsWith(flatPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    var sub = path[flatPrefix.Length..].Trim('/');
                    var segments = sub.Split('/', StringSplitOptions.RemoveEmptyEntries);

                    // GET /v3-flatcontainer/{id}/index.json
                    if (segments.Length == 2 && string.Equals(segments[1], "index.json", StringComparison.OrdinalIgnoreCase))
                    {
                        var idLower = segments[0].ToLowerInvariant();
                        if (!_packages.TryGetValue(idLower, out var versions) || versions.IsEmpty)
                        {
                            await WriteResponseAsync(stream, 404, "Not Found", "text/plain", Encoding.UTF8.GetBytes("Not Found"), null, cancellationToken).ConfigureAwait(false);
                            return;
                        }

                        var versionsJson = JsonSerializer.Serialize(new
                        {
                            versions = versions.Keys.OrderBy(static v => v, StringComparer.OrdinalIgnoreCase).ToArray(),
                        });
                        await WriteResponseAsync(stream, 200, "OK", "application/json", Encoding.UTF8.GetBytes(versionsJson), null, cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    // GET /v3-flatcontainer/{id}/{version}/{id}.{version}.nupkg
                    if (segments.Length == 3 && segments[2].EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
                    {
                        var idLower = segments[0].ToLowerInvariant();
                        var verLower = segments[1].ToLowerInvariant();
                        if (_packages.TryGetValue(idLower, out var versions) &&
                            versions.TryGetValue(verLower, out var nupkgBytes))
                        {
                            await WriteResponseAsync(stream, 200, "OK", "application/octet-stream", nupkgBytes, null, cancellationToken).ConfigureAwait(false);
                            return;
                        }
                    }
                }

                await WriteResponseAsync(stream, 404, "Not Found", "text/plain", Encoding.UTF8.GetBytes("Not Found"), null, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
            {
                // Client disconnected or server shutting down.
            }
        }
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream,
        int statusCode,
        string reasonPhrase,
        string contentType,
        byte[] body,
        string? extraHeaders,
        CancellationToken cancellationToken)
    {
        var headerText =
            $"HTTP/1.1 {statusCode} {reasonPhrase}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n" +
            (extraHeaders ?? string.Empty) +
            "\r\n";

        var headerBytes = Encoding.ASCII.GetBytes(headerText);
        await stream.WriteAsync(headerBytes, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public readonly record struct AuthCheckResult(bool IsAuthorized, int StatusCode, string ReasonPhrase)
    {
        public static AuthCheckResult Ok => new(true, 200, "OK");

        public static AuthCheckResult Fail(int statusCode, string reasonPhrase) => new(false, statusCode, reasonPhrase);
    }
}
