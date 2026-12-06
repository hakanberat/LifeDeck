using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LifeDeck.Tests;

internal sealed class PublishedSiteServer : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly string _root;
    private Task? _loop;

    public PublishedSiteServer()
    {
        _root = Path.GetFullPath(TestProjectPaths.PublishRoot);

        if (!File.Exists(Path.Combine(_root, "index.html")))
        {
            throw new FileNotFoundException(
                "Published application not found. Run dotnet publish to artifacts/publish first.");
        }

        ContentSecurityPolicy = BuildContentSecurityPolicy(
            Path.Combine(_root, "index.html"));

        var port = GetFreePort();
        BaseUrl = $"http://127.0.0.1:{port}/";
        _listener.Prefixes.Add(BaseUrl);
    }

    public string BaseUrl { get; }
    public string ContentSecurityPolicy { get; }

    public void Start()
    {
        _listener.Start();
        _loop = ServeAsync(_cancellation.Token);
    }

    public async ValueTask DisposeAsync()
    {
        _cancellation.Cancel();
        _listener.Close();

        if (_loop is not null)
        {
            try
            {
                await _loop;
            }
            catch (OperationCanceledException)
            {
            }
            catch (HttpListenerException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        _cancellation.Dispose();
    }

    private async Task ServeAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var context = await _listener.GetContextAsync();
            _ = Task.Run(() => RespondAsync(context), cancellationToken);
        }
    }

    private async Task RespondAsync(HttpListenerContext context)
    {
        try
        {
            AddSecurityHeaders(context.Response);
            var path = Uri.UnescapeDataString(context.Request.Url!.AbsolutePath);

            if (path.Equals("/healthz", StringComparison.Ordinal))
            {
                await WriteAsync(context.Response, "text/plain; charset=utf-8", "ok\n"u8.ToArray());
                return;
            }

            var relativePath = path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            var candidate = Path.GetFullPath(Path.Combine(_root, relativePath));
            var rootPrefix = _root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(candidate, _root, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
                context.Response.Close();
                return;
            }

            if (Directory.Exists(candidate))
                candidate = Path.Combine(candidate, "index.html");

            if (!File.Exists(candidate) && !Path.HasExtension(path))
                candidate = Path.Combine(_root, "index.html");

            if (!File.Exists(candidate))
            {
                context.Response.Headers["Cache-Control"] = "no-store";
                context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                context.Response.Close();
                return;
            }

            context.Response.ContentType = ContentType(candidate);
            context.Response.Headers["Cache-Control"] =
                candidate.Contains($"{Path.DirectorySeparatorChar}_framework{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                    ? "public, max-age=31536000, immutable"
                    : Path.GetFileName(candidate) is "index.html" or "service-worker.js" or "service-worker-assets.js"
                        ? "no-cache"
                        : "public, max-age=3600";
            var bytes = await File.ReadAllBytesAsync(candidate);
            await WriteAsync(context.Response, context.Response.ContentType, bytes);
        }
        catch
        {
            if (context.Response.OutputStream.CanWrite)
                context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
            context.Response.Close();
        }
    }

    private void AddSecurityHeaders(HttpListenerResponse response)
    {
        response.Headers["Content-Security-Policy"] = ContentSecurityPolicy;
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["X-Frame-Options"] = "DENY";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["Permissions-Policy"] =
            "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
    }

    private static string BuildContentSecurityPolicy(string indexPath)
    {
        var html = File.ReadAllText(indexPath);
        var match = Regex.Match(
            html,
            "<script\\s+type=[\"']importmap[\"'][^>]*>(.*?)</script>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);

        if (!match.Success || string.IsNullOrWhiteSpace(match.Groups[1].Value))
            throw new InvalidDataException("Published import map was not generated.");

        var content = match.Groups[1].Value.ReplaceLineEndings("\n");
        var hash = Convert.ToBase64String(
            SHA256.HashData(Encoding.UTF8.GetBytes(content)));

        return
            "default-src 'self'; base-uri 'self'; object-src 'none'; " +
            "frame-ancestors 'none'; form-action 'self'; " +
            "img-src 'self' data:; font-src 'self'; " +
            "style-src 'self' 'unsafe-inline'; " +
            $"script-src 'self' 'wasm-unsafe-eval' 'sha256-{hash}'; " +
            "connect-src 'self' https://api.frankfurter.dev " +
            "https://api.open-meteo.com https://geocoding-api.open-meteo.com; " +
            "worker-src 'self'; manifest-src 'self'";
    }

    private static async Task WriteAsync(
        HttpListenerResponse response,
        string contentType,
        byte[] bytes)
    {
        response.ContentType = contentType;
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
        response.Close();
    }

    private static string ContentType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" or ".mjs" => "text/javascript; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".webmanifest" => "application/manifest+json; charset=utf-8",
            ".wasm" => "application/wasm",
            ".png" => "image/png",
            ".svg" => "image/svg+xml",
            ".ico" => "image/x-icon",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".ttf" => "font/ttf",
            ".dat" or ".blat" => "application/octet-stream",
            _ => "application/octet-stream"
        };

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
