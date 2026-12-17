using System.Text.Json.Nodes;
using Sandbox.Application;

Console.InputEncoding = System.Text.Encoding.UTF8;
Console.OutputEncoding = new System.Text.UTF8Encoding(false);
if (args.Length > 0 && args[0] == "--graph-helper")
{
    try
    {
        await GraphHelper.RunAsync(args[1..]);
    }
    catch (Exception e) { await Console.Error.WriteLineAsync(e.Message); Environment.ExitCode = 1; }
    return;
}
bool direct = args.Contains("--call");
int wi = Array.IndexOf(args, "--workspace-root");
string home = Environment.GetEnvironmentVariable("WLA_SANDBOX_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WLA", "MiliastraSandbox");
string workspace = wi >= 0 && wi + 1 < args.Length ? args[wi + 1] : Path.Combine(home, "workspaces");
bool allowOnline = args.Contains("--online");
var bridge = new Bridge(direct, workspace, allowOnline);

async Task<JsonObject> Execute(JsonObject input)
{
    try
    {
        return await bridge.InvokeAsync(input["method"]?.GetValue<string>() ?? "", input["params"] as JsonObject ?? new());
    }
    catch (BridgeException e) { return new() { ["status"] = "error", ["error"] = new JsonObject { ["code"] = e.Code, ["message"] = e.Message } }; }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Text.Json.JsonException)
    {
        return new()
        {
            ["status"] = "error",
            ["error"] = new JsonObject { ["code"] = "OPERATION_FAILED", ["message"] = e.Message }
        };
    }
}

if (direct)
{
    string? line = await Console.In.ReadLineAsync();
    try
    {
        Console.WriteLine((await Execute(JsonNode.Parse((line ?? "").TrimStart('\uFEFF'))!.AsObject())).ToJsonString());
    }
    catch (Exception e) { Console.WriteLine(new JsonObject { ["status"] = "error", ["error"] = new JsonObject { ["code"] = "INVALID_ARGUMENT", ["message"] = e.Message } }.ToJsonString()); }
    return;
}
string[] tools = ["session.list", "session.open", "session.attach", "session.close", "editor.operations", "editor.transaction", "graph.list", "graph.get", "signal.list", "signal.references", "resource.list", "resource.references", "validation.run", "backup.list", "backup.get", "backup.create", "backup.restore", "editor.invoke", "assets.search", "assets.audit", "data.status", "data.check_version", "data.sources", "audio.bindings", "visual.bindings", "sources.search", "node.definition", .. (allowOnline ? new[] { "online.sessions", "online.invoke" } : [])];
JsonObject Tool(string name)
{
    var properties = new JsonObject();
    var required = new JsonArray();
    void Add(string key, string type, string description, bool mandatory = false)
    {
        properties[key] = new JsonObject { ["type"] = type, ["description"] = description };
        if (mandatory)
            required.Add(key);
    }
    if (name is not ("session.list" or "session.open" or "assets.search" or "assets.audit" or "data.status" or "data.check_version" or "data.sources" or "audio.bindings" or "visual.bindings" or "sources.search" or "node.definition" or "online.sessions" or "editor.operations"))
        Add("session", "string", name == "online.invoke" ? "在线会话 token" : "副本宿主会话 ID", true);
    if (name == "session.open")
    {
        Add("levelPath", "string", "工作副本 GIL 的绝对路径", true);
        Add("openWpf", "boolean", "是否打开 WPF，默认 false");
    }
    if (name == "editor.invoke")
    {
        Add("operation", "string", "编辑操作名称", true);
        Add("arguments", "object", "操作参数", true);
        Add("preview", "boolean", "事务预演");
    }
    if (name == "editor.transaction")
    {
        Add("changes", "array", "事务步骤：operation 和 arguments", true);
        Add("preview", "boolean", "仅预演");
    }
    if (name == "graph.get")
    {
        Add("family", "string", "图族编号", true);
        Add("id", "string", "节点图编号", true);
    }
    if (name == "graph.list")
        Add("includeCompound", "boolean", "包括复合节点内部图");
    if (name == "signal.references")
        Add("name", "string", "关卡中的信号名称", true);
    if (name == "resource.references")
    {
        Add("key", "object", "资源键 {domain,kind,subtype,id}，各值为十进制字符串", true);
        Add("direction", "string", "both、incoming 或 outgoing");
    }
    if (name == "online.invoke")
    {
        Add("pid", "integer", "在线 WPF 进程 ID", true);
        Add("operation", "string", "在线画布操作", true);
        Add("arguments", "object", "操作参数");
    }
    if (name is "backup.get" or "backup.restore")
        Add("id", "string", "备份 ID", true);
    if (name == "backup.restore")
        Add("preview", "boolean", "仅预演", true);
    if (name is "editor.invoke" or "editor.transaction" or "backup.restore")
    {
        Add("expectedRevision", "string", "写操作需要上次读取的 SHA-256 修订号", name != "editor.invoke");
        Add("requestId", "string", "写操作需要唯一请求标识", name != "editor.invoke");
    }
    if (name == "node.definition")
    {
        Add("id", "string", "节点定义 ID 字符串，用于精确查询节点定义", true);
        properties["id"]!["minLength"] = 1;
        properties["id"]!["maxLength"] = 32;
        Add("source", "string", "数据来源，默认 pack");
        properties["source"]!["enum"] = new JsonArray("pack", "editor");
    }
    if (name == "visual.bindings")
    {
        Add("type", "string", "资源类型");
        properties["type"]!["enum"] = new JsonArray("icon", "effect", "object", "image", "ui_effect");
        Add("query", "string", "名称或 ID");
        properties["query"]!["maxLength"] = 128;
        Add("offset", "integer", "分页偏移");
        properties["offset"]!["minimum"] = 0;
        properties["offset"]!["maximum"] = int.MaxValue;
        properties["offset"]!["default"] = 0;
        Add("limit", "integer", "结果数量");
        properties["limit"]!["minimum"] = 1;
        properties["limit"]!["maximum"] = 100;
        properties["limit"]!["default"] = 20;
        Add("verify", "boolean", "检查预览文件和哈希");
        properties["verify"]!["default"] = false;
    }
    if (name == "audio.bindings")
    {
        Add("type", "string", "音频类型");
        properties["type"]!["enum"] = new JsonArray("sfx", "music");
        Add("status", "string", "绑定状态");
        properties["status"]!["enum"] = new JsonArray("bound", "ambiguous", "unresolved");
        Add("query", "string", "名称或 ID");
        properties["query"]!["maxLength"] = 128;
        Add("offset", "integer", "分页偏移");
        properties["offset"]!["minimum"] = 0;
        properties["offset"]!["maximum"] = int.MaxValue;
        properties["offset"]!["default"] = 0;
        Add("limit", "integer", "结果数量");
        properties["limit"]!["minimum"] = 1;
        properties["limit"]!["maximum"] = 100;
        properties["limit"]!["default"] = 20;
    }
    if (name == "sources.search")
    {
        Add("type", "string", "节点定义或原生预制体", true);
        properties["type"]!["enum"] = new JsonArray("node_definition", "object");
        Add("query", "string", "名称或 ID");
        properties["query"]!["maxLength"] = 128;
        Add("limit", "integer", "结果数，默认 20");
        properties["limit"]!["minimum"] = 1;
        properties["limit"]!["maximum"] = 100;
        properties["limit"]!["default"] = 20;
    }
    if (name == "assets.audit")
    {
        Add("type", "string", "sfx、music、image 或 ui_effect；image 和原生 icon、ui_effect 和原生 effect 分属不同类型");
        properties["type"]!["enum"] = new JsonArray("sfx", "music", "image", "ui_effect");
        Add("status", "string", "按覆盖状态筛选");
        properties["status"]!["enum"] = new JsonArray("matched", "missingLocal", "localOnly", "nameChanged");
        Add("offset", "integer", "分页偏移");
        Add("limit", "integer", "每页 1 至 100 条");
        Add("verify", "boolean", "检查预览文件和哈希，默认 false");
        properties["verify"]!["default"] = false;
        properties["offset"]!["minimum"] = 0;
        properties["offset"]!["maximum"] = int.MaxValue;
        properties["limit"]!["minimum"] = 1;
        properties["limit"]!["maximum"] = 100;
    }
    if (name == "assets.search")
    {
        Add("type", "string", "资源类型；image 与原生 icon、ui_effect 与原生 effect 是不同类型，也可查询其他原生类型");
        properties["type"]!["maxLength"] = 128;
        Add("query", "string", "资源 ID 字符串、名称、分类或标签查询");
        properties["query"]!["maxLength"] = 32768;
        Add("limit", "integer", "结果数量，1 至 1000");
        properties["limit"]!["minimum"] = 1;
        properties["limit"]!["maximum"] = 1000;
    }
    string description = name switch
    {
        "audio.bindings" => "只读查询已构建的音频绑定索引。",
        "visual.bindings" => "只读查询视觉绑定索引和本地预览。",
        "data.status" => "查询当前数据包版本、指纹及各类型数量，无需关卡副本。",
        "data.check_version" => "检查本机游戏版本和编辑器来源是否与已适配版本一致。",
        "data.sources" => "检查已配置游戏的数据来源和当前数据包绑定状态。",
        "sources.search" => "只读检索已配置游戏的节点和预制体。",
        "node.definition" => "按节点定义 ID 查询当前数据包中的节点，无需关卡副本。",
        "assets.search" => "检索原生资源及配置的本地目录，无需关卡副本。",
        "assets.audit" => "审计原生目录与本地目录的覆盖情况，无需关卡副本；可选验证预览文件。",
        _ => name.StartsWith("online.") ? "显式启用的游戏在线会话：" + name : "仅操作已登记工作副本：" + name
    };
    return new JsonObject { ["name"] = name, ["description"] = description, ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = required, ["additionalProperties"] = false } };
}
async Task<JsonObject?> Handle(string line)
{
    JsonNode? id = null;
    try
    {
        var req = JsonNode.Parse(line)!.AsObject();
        id = req["id"]?.DeepClone();
        var method = req["method"]?.ToString();
        if (id == null)
            return null;
        JsonNode result;
        if (method == "initialize")
        {
            string requested = req["params"]?["protocolVersion"]?.ToString() ?? "";
            result = new JsonObject { ["protocolVersion"] = requested is "2024-11-05" or "2025-03-26" or "2025-06-18" ? requested : "2025-03-26", ["capabilities"] = new JsonObject { ["tools"] = new JsonObject(), ["resources"] = new JsonObject() }, ["serverInfo"] = new JsonObject { ["name"] = "miliastra-sandbox", ["version"] = typeof(Bridge).Assembly.GetName().Version!.ToString(3) } };
        }
        else if (method == "ping")
            result = new JsonObject();
        else if (method == "tools/list")
            result = new JsonObject { ["tools"] = new JsonArray(tools.Select(t => (JsonNode)Tool(t)).ToArray()) };
        else if (method == "resources/list")
            result = new JsonObject { ["resources"] = new JsonArray() };
        else if (method == "resources/templates/list")
            result = new JsonObject { ["resourceTemplates"] = new JsonArray() };
        else if (method == "tools/call")
        {
            var p = req["params"]?.AsObject() ?? new();
            if (!tools.Contains(p["name"]?.ToString()))
                throw new BridgeException("METHOD_NOT_FOUND", "未公开的工具");
            var value = await Execute(new JsonObject { ["method"] = p["name"]?.DeepClone(), ["params"] = p["arguments"]?.DeepClone() });
            result = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = value.ToJsonString() }), ["structuredContent"] = value.DeepClone(), ["isError"] = value["status"]?.ToString() == "error" };
        }
        else
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not found" } };
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
    }
    catch (Exception e) { return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = -32600, ["message"] = e.Message } }; }
}
if (args.Contains("--http"))
{
    int pi = Array.IndexOf(args, "--port");
    int port = pi >= 0 && pi + 1 < args.Length && int.TryParse(args[pi + 1], out int parsed) ? parsed : 8765;
    await Console.Error.WriteLineAsync($"MCP: http://127.0.0.1:{port}/mcp");
    await HttpTransport.RunAsync(port, Environment.GetEnvironmentVariable("WLA_MCP_TOKEN") ?? "", Handle, CancellationToken.None);
    return;
}
while (await Console.In.ReadLineAsync() is { } line) { var response = await Handle(line); if (response != null) Console.WriteLine(response.ToJsonString()); }
