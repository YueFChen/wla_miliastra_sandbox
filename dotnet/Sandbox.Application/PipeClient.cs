using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Sandbox.Application;

public sealed class BridgeException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public static class PipeClient
{
    const int Limit = 64 * 1024 * 1024;
    public static async Task<JsonObject> CallAsync(string name, JsonObject request, CancellationToken token = default)
    {
        if (!Regex.IsMatch(name, @"^(WlaSandbox-[0-9a-f]{32}|MiliastraOnline-[0-9]{1,10})$", RegexOptions.CultureInvariant))
            throw new BridgeException("UNKNOWN_SESSION", "无效的编辑器管道");
        byte[] bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(request);
        if (bytes.Length > Limit)
            throw new BridgeException("REQUEST_TOO_LARGE", "请求超过 64 MiB");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(timeout.Token);
            byte[] header = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
            await pipe.WriteAsync(header, timeout.Token);
            await pipe.WriteAsync(bytes, timeout.Token);
            await pipe.FlushAsync(timeout.Token);
            await pipe.ReadExactlyAsync(header, timeout.Token);
            int length = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (length <= 0 || length > Limit)
                throw new BridgeException("INVALID_RESPONSE", "宿主返回无效长度");
            bytes = new byte[length];
            await pipe.ReadExactlyAsync(bytes, timeout.Token);
            return JsonNode.Parse(bytes)?.AsObject() ?? throw new BridgeException("INVALID_RESPONSE", "宿主响应不是对象");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new BridgeException("SESSION_UNAVAILABLE", "等待编辑器管道超时"); }
        catch (IOException e) { throw new BridgeException("CONNECTION_LOST", "管道通信中断，请以原请求标识核对：" + e.Message); }
    }
}
