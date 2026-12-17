using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Sandbox.Application;

public static class HttpTransport
{
    public static async Task RunAsync(int port, string token, Func<string, Task<JsonObject?>> handler, CancellationToken cancellationToken)
    {
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port));
        if (string.IsNullOrWhiteSpace(token) || token.Length < 32)
            throw new BridgeException("AUTH_REQUIRED", "HTTP 必须使用至少 32 字符的 WLA_MCP_TOKEN");
        byte[] secret = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        async Task Respond(HttpListenerContext context)
        {
            try
            {
                var request = context.Request;
                var response = context.Response;
                if (request.RemoteEndPoint == null || !IPAddress.IsLoopback(request.RemoteEndPoint.Address) || request.Headers["Origin"] != null ||
                    request.UserHostName != $"127.0.0.1:{port}")
                {
                    response.StatusCode = 403;
                    return;
                }
                if (request.Url?.AbsolutePath is not ("/mcp" or "/mcp/"))
                {
                    response.StatusCode = 404;
                    return;
                }
                if (request.HttpMethod != "POST")
                {
                    response.StatusCode = 405;
                    return;
                }
                string auth = request.Headers["Authorization"] ?? "";
                if (!auth.StartsWith("Bearer ", StringComparison.Ordinal) || !CryptographicOperations.FixedTimeEquals(secret, SHA256.HashData(Encoding.UTF8.GetBytes(auth[7..]))))
                {
                    response.StatusCode = 401;
                    return;
                }
                if (request.ContentType?.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase) != true)
                {
                    response.StatusCode = 415;
                    return;
                }
                if (request.ContentLength64 > 1024 * 1024)
                {
                    response.StatusCode = 413;
                    return;
                }
                using var input = new MemoryStream();
                byte[] buffer = new byte[8192];
                int count;
                while ((count = await request.InputStream.ReadAsync(buffer, cancellationToken)) != 0)
                {
                    if (input.Length + count > 1024 * 1024)
                    {
                        response.StatusCode = 413;
                        return;
                    }
                    input.Write(buffer, 0, count);
                }
                var result = await handler(Encoding.UTF8.GetString(input.ToArray()));
                if (result == null)
                {
                    response.StatusCode = 202;
                    return;
                }
                byte[] bytes = Encoding.UTF8.GetBytes(result.ToJsonString());
                response.ContentType = "application/json";
                response.ContentLength64 = bytes.Length;
                await response.OutputStream.WriteAsync(bytes, cancellationToken);
            }
            catch (Exception) { try { context.Response.StatusCode = 500; } catch { } }
            finally { context.Response.Close(); }
        }
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var ctx = await listener.GetContextAsync().WaitAsync(cancellationToken);
                _ = Respond(ctx);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }
}
