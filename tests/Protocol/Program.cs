using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json.Nodes;
using Sandbox.Application;

await DataQueryTests.Check();
await WorkspaceTests.Check();
string name = "WlaSandbox-" + Guid.NewGuid().ToString("N");
async Task Server()
{
    await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    await server.WaitForConnectionAsync();
    byte[] h = new byte[4];
    await server.ReadExactlyAsync(h);
    byte[] request = new byte[BinaryPrimitives.ReadInt32LittleEndian(h)];
    await server.ReadExactlyAsync(request);
    if (JsonNode.Parse(request)?["action"]?.ToString() != "info")
        throw new Exception("bad request");
    byte[] response = System.Text.Encoding.UTF8.GetBytes("{\"status\":\"ok\",\"data\":{\"test\":true}}");
    BinaryPrimitives.WriteInt32LittleEndian(h, response.Length);
    await server.WriteAsync(h);
    await server.WriteAsync(response);
}
var serving = Server();
var result = await PipeClient.CallAsync(name, new JsonObject { ["action"] = "info" });
await serving;
if (result["data"]?["test"]?.GetValue<bool>() != true) throw new Exception("bad response");
try
{
    await PipeClient.CallAsync("BeyondOfflineMcp-" + Guid.NewGuid().ToString("N"), new());
    throw new Exception("old pipe accepted");
}
catch (BridgeException e) when (e.Code == "UNKNOWN_SESSION") { }
Console.WriteLine("pipe framing and legacy pipe rejection passed");
// Minimal class graph: inspect exported document category without requiring game files.
byte[] graph = [10, 6, 16, 164, 156, 1, 40, 1, 18, 1, 65];
byte[] gil = new byte[26];
gil[19] = 2;
gil[20] = 10;
gil[21] = 0;
byte[] gia = GraphGia.Export(gil, graph, "test.gia");
if (BinaryPrimitives.ReadInt32BigEndian(gia.AsSpan(8, 4)) != 806 || !gia.AsSpan().Contains((byte)23)) throw new Exception("class graph GIA category missing");
Console.WriteLine("class graph GIA envelope passed");
byte[] Var(ulong n) { using var m = new MemoryStream(); do { byte b = (byte)(n & 127); n >>= 7; m.WriteByte((byte)(b | (n > 0 ? 128 : 0))); } while (n > 0); return m.ToArray(); }
byte[] Join(params byte[][] values) => values.SelectMany(x => x).ToArray();
byte[] Num(int f, ulong n) => Join(Var((ulong)f << 3), Var(n));
byte[] Msg(int f, byte[] b) => Join(Var(((ulong)f << 3) | 2), Var((ulong)b.Length), b);
byte[] missingGraph = Join(Msg(1, Join(Num(2, 20004), Num(5, 1))), Msg(3, Msg(2, Join(Num(3, 22001), Num(5, 99)))));
try
{
    _ = GraphGia.Export(gil, missingGraph, "missing.gia");
    throw new Exception("missing graph definition accepted");
}
catch (BridgeException e) when (e.Code == "MISSING_DEPENDENCY") { }
byte[] definition = Msg(1, Msg(4, Msg(1, Num(5, 99))));
byte[] section = Msg(2, definition), root = Msg(10, section), packaged = new byte[root.Length + 24];
BinaryPrimitives.WriteInt32BigEndian(packaged.AsSpan(16, 4), root.Length);
root.CopyTo(packaged, 20);
byte[] withDependency = GraphGia.Export(packaged, missingGraph, "dependency.gia");
if (withDependency.Length <= gia.Length) throw new Exception("graph dependency omitted");
Console.WriteLine("graph GIA dependency and missing dependency passed");
byte[] Def(ulong id, ulong op) => Msg(1, Join(Msg(4, Msg(1, Num(5, id))), Msg(107, Join(Num(1, op), Msg(op == 1001 ? 101 : 102, Msg(1, [83]))))));
byte[] signalSection = Join(Msg(2, Def(99, 1001)), Msg(2, Def(100, 1002))), signalRoot = Msg(10, signalSection), signalGil = new byte[signalRoot.Length + 24];
BinaryPrimitives.WriteInt32BigEndian(signalGil.AsSpan(16, 4), signalRoot.Length);
signalRoot.CopyTo(signalGil, 20);
if (GraphGia.Export(signalGil, missingGraph, "signal.gia").Length <= withDependency.Length) throw new Exception("signal role closure omitted");
Console.WriteLine("graph GIA signal role closure passed");
string workspace = Path.Combine(Path.GetTempPath(), "wla-protocol-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(workspace);
try
{
    string rootFile = Path.Combine(workspace, "123.gil");
    await File.WriteAllBytesAsync(rootFile, gil);
    var scoped = new Bridge(false, workspace);
    try
    {
        await scoped.InvokeAsync("session.open", new JsonObject { ["levelPath"] = rootFile, ["openWpf"] = false });
        throw new Exception("unregistered GIL accepted");
    }
    catch (BridgeException e) when (e.Code == "COPY_REQUIRED") { }
    string stage = Path.Combine(workspace, "123-test");
    Directory.CreateDirectory(stage);
    string staged = Path.Combine(stage, "123.gil");
    File.Copy(rootFile, staged);
    await File.WriteAllTextAsync(Path.Combine(stage, "stage.json"), new JsonObject { ["levelId"] = 123, ["source"] = rootFile, ["files"] = new JsonObject { ["123.gil"] = new string('a', 64) } }.ToJsonString());
    string hardlink = Path.Combine(stage, "hardlink.gil");
    if (!Native.CreateHardLink(hardlink, staged, IntPtr.Zero))
        throw new Exception("cannot create hard link test");
    try
    {
        await scoped.InvokeAsync("session.open", new JsonObject { ["levelPath"] = staged, ["openWpf"] = false });
        throw new Exception("hard-linked GIL accepted");
    }
    catch (BridgeException e) when (e.Code == "COPY_REQUIRED") { }
    File.Delete(hardlink);
    Console.WriteLine("hard-link rejection passed");
    string symlink = Path.Combine(stage, "link");
    try
    {
        Directory.CreateSymbolicLink(symlink, workspace);
    }
    catch (Exception e) when (e is UnauthorizedAccessException or IOException) { symlink = ""; }
    if (symlink != "")
    {
        try
        {
            await scoped.InvokeAsync("session.open", new JsonObject { ["levelPath"] = staged, ["openWpf"] = false });
            throw new Exception("linked stage accepted");
        }
        catch (BridgeException e) when (e.Code == "COPY_REQUIRED") { }
        Directory.Delete(symlink);
    }
    string sessionId = Guid.NewGuid().ToString("N"), oldHome = Environment.GetEnvironmentVariable("WLA_SANDBOX_HOME") ?? "";
    Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", workspace);
    async Task ServeClose()
    {
        foreach (string expected in new[] { "info", "close" })
        {
            await using var server = new NamedPipeServerStream("WlaSandbox-" + sessionId, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await server.WaitForConnectionAsync();
            byte[] h = new byte[4];
            await server.ReadExactlyAsync(h);
            byte[] b = new byte[BinaryPrimitives.ReadInt32LittleEndian(h)];
            await server.ReadExactlyAsync(b);
            if (JsonNode.Parse(b)?["action"]?.ToString() != expected)
                throw new Exception("unexpected close action");
            var response = new JsonObject { ["status"] = "ok", ["session"] = sessionId, ["revision"] = new string('a', 64), ["data"] = new JsonObject { ["instance"] = sessionId, ["levelPath"] = staged, ["home"] = workspace, ["backend"] = typeof(Bridge).Assembly.GetName().Version!.ToString(3), ["protocol"] = 1, ["connections"] = 0 } };
            byte[] bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(response);
            BinaryPrimitives.WriteInt32LittleEndian(h, bytes.Length);
            await server.WriteAsync(h);
            await server.WriteAsync(bytes);
        }
    }
    try
    {
        var servingClose = ServeClose();
        var closed = await scoped.InvokeAsync("session.close", new JsonObject { ["session"] = sessionId });
        await servingClose;
        if (closed["status"]?.ToString() != "ok")
            throw new Exception("scoped session.close failed");
        Console.WriteLine("scoped session.close passed");
    }
    finally { Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", oldHome); }
    Console.WriteLine(symlink == "" ? "unregistered workspace rejection passed; symlink test skipped (privilege)" : "unregistered and linked workspace rejection passed");
}
finally { Directory.Delete(workspace, true); }
string? testDataRoot = Environment.GetEnvironmentVariable("WLA_DATA_TEST_ROOT");
string? testPack = string.IsNullOrWhiteSpace(testDataRoot) ? null : Path.Combine(testDataRoot, "current");
if (testPack != null && Directory.Exists(testPack))
{
    string testHome = Path.Combine(Path.GetTempPath(), "wla-assets-" + Guid.NewGuid().ToString("N")), target = Path.Combine(testHome, "data", "current");
    Directory.CreateDirectory(target);
    string? previous = Environment.GetEnvironmentVariable("WLA_SANDBOX_HOME");
    try
    {
        foreach (string file in Directory.EnumerateFiles(testPack))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        await File.WriteAllTextAsync(Path.Combine(testHome, "asset-sources.json"), "{broken");
        Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", testHome);
        var search = await new Bridge(true).InvokeAsync("assets.search", new JsonObject { ["type"] = "music", ["limit"] = 1 });
        if (search["data"]?["items"]?.AsArray().Count != 1 || search["data"]?["warnings"]?.AsArray().Count < 1)
            throw new Exception("asset config fallback failed");
        await File.WriteAllTextAsync(Path.Combine(testHome, "asset-sources.json"), new JsonObject { ["sfx"] = @"\\server\share" }.ToJsonString());
        search = await new Bridge(true).InvokeAsync("assets.search", new JsonObject { ["type"] = "music", ["limit"] = 1 });
        if (search["data"]?["items"]?.AsArray().Count != 1 || search["data"]?["warnings"]?.AsArray().Count < 1)
            throw new Exception("UNC root accepted");
        Console.WriteLine("invalid asset config retains native results and warning");
    }
    finally { Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", previous); Directory.Delete(testHome, true); }
}
else
    Console.WriteLine("asset config integration skipped: WLA_DATA_TEST_ROOT/current not configured");
var socket = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
socket.Start();
int port = ((System.Net.IPEndPoint)socket.LocalEndpoint).Port;
socket.Stop();
using var cancellation = new CancellationTokenSource();
string token = new string('x', 32);
var service = HttpTransport.RunAsync(port, token, line => Task.FromResult<JsonObject?>(new JsonObject { ["echo"] = line }), cancellation.Token);
try
{
    using var client = new HttpClient();
    string url = $"http://127.0.0.1:{port}/mcp";
    using var unauthorized = await client.PostAsync(url, new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
    if (unauthorized.StatusCode != System.Net.HttpStatusCode.Unauthorized)
        throw new Exception("HTTP auth missing");
    client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", new string('y', 32));
    using var incorrect = await client.PostAsync(url, new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
    if (incorrect.StatusCode != System.Net.HttpStatusCode.Unauthorized)
        throw new Exception("wrong HTTP token accepted");
    client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
    using var success = await client.PostAsync(url, new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
    if (!success.IsSuccessStatusCode || (await success.Content.ReadAsStringAsync()).Length == 0)
        throw new Exception("HTTP response failed");
    using var origin = new HttpRequestMessage(HttpMethod.Post, url);
    origin.Headers.Add("Origin", "https://evil.invalid");
    origin.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
    using var blocked = await client.SendAsync(origin);
    if (blocked.StatusCode != System.Net.HttpStatusCode.Forbidden)
        throw new Exception("HTTP Origin accepted");
    using var invalidType = await client.PostAsync(url, new StringContent("{}", System.Text.Encoding.UTF8, "text/plain"));
    if (invalidType.StatusCode != System.Net.HttpStatusCode.UnsupportedMediaType)
        throw new Exception("invalid HTTP content type accepted");
    Console.WriteLine("HTTP auth, request, and Origin rejection passed");
}
finally { cancellation.Cancel(); await service; }

static class Native
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    internal static extern bool CreateHardLink(string name, string existing, IntPtr security);
}
