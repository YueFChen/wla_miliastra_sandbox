using System.Text.Json.Nodes;

namespace Sandbox.Application;

public static class GraphHelper
{
    public static async Task RunAsync(string[] args)
    {
        if (args.Length >= 3 && args[0] is "copy-revision" or "destinations" or "duplicate")
        {
            using var raw = new MemoryStream();
            await Console.OpenStandardInput().CopyToAsync(raw);
            byte[] graph = raw.ToArray(), header = Wire.One(graph, 1);
            if (Wire.Num(header, 3) != 21001)
                throw new BridgeException("INVALID_GRAPH", "当前类型不支持另存为普通节点图");
            var bridge = new Bridge(true);
            var sessions = await bridge.InvokeAsync("session.list", new());
            var matches = sessions["data"]!["sessions"]!.AsArray().Where(n => n?["pid"]?.ToString() == args[2] && string.Equals(n?["levelPath"]?.ToString(), Path.GetFullPath(args[1]), StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1)
                throw new BridgeException("SESSION_UNAVAILABLE", "无法唯一匹配关卡宿主");
            var match = matches[0]!;
            string revision = match["revision"]!.ToString(), session = match["session"]!.ToString();
            if (args[0] == "copy-revision")
            {
                Console.WriteLine(revision);
                return;
            }
            if (args[0] == "duplicate")
            {
                if (args.Length != 6)
                    throw new BridgeException("INVALID_ARGUMENT", "缺少另存参数");
                var result = await PipeClient.CallAsync("WlaSandbox-" + session, new JsonObject
                {
                    ["action"] = "transaction",
                    ["requestId"] = Guid.NewGuid().ToString("N"),
                    ["expectedRevision"] = args[3],
                    ["changes"] = new JsonArray(new JsonObject { ["operation"] = "graph.duplicate", ["arguments"] = new JsonObject { ["recordBase64"] = Convert.ToBase64String(graph), ["folderId"] = args[4], ["name"] = args[5] } })
                });
                if (result["status"]?.ToString() != "ok")
                    throw new BridgeException(result["error"]?["code"]?.ToString() ?? "OPERATION_FAILED", result["error"]?["message"]?.ToString() ?? "另存失败");
                Console.WriteLine(result["data"]!["results"]![0]!["id"]!.ToString());
                return;
            }
            ulong family = Wire.Num(header, 2);
            int category = family switch
            {
                20000 => 4,
                20001 => 13,
                20002 => 14,
                20003 => 15,
                20004 => 16,
                20005 => 20,
                20007 => 58,
                20008 => 59,
                20009 => 60,
                _ => throw new BridgeException("INVALID_GRAPH", "未知图族")
            };
            byte[] gil = await File.ReadAllBytesAsync(args[1]);
            if (gil.Length < 24 || Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(gil)) != revision)
                throw new BridgeException("REVISION_CONFLICT", "关卡已变化");
            var categoryRow = Wire.Values(Wire.One(gil[20..^4], 6), 1).FirstOrDefault(c => Wire.Num(c, 1) == (ulong)category) ?? throw new BridgeException("NOT_FOUND", "未找到图目录");
            var folders = new JsonArray();
            string? selected = null;
            void Walk(byte[] item, string parent)
            {
                string label = Wire.Text(item, 1), name = parent + (parent == "" && label == "root" ? "本分类根目录" : label);
                string id = Wire.Num(item, 3).ToString();
                folders.Add(new JsonObject { ["id"] = id, ["name"] = name });
                if (Wire.Values(item, 5).Any(entry => Wire.Num(entry, 2) == Wire.Num(header, 5)))
                    selected = id;
                foreach (byte[] child in Wire.Values(item, 4))
                    Walk(child, name + " / ");
            }
            foreach (int slot in new[] { 2, 3 })
            foreach (byte[] item in Wire.Values(categoryRow, slot))
                Walk(item, "");
            Console.WriteLine(new JsonObject { ["folders"] = folders, ["selected"] = selected, ["revision"] = revision }.ToJsonString());
            return;
        }
        if (args.Length != 4 || args[0] is not ("json" or "gia"))
            throw new BridgeException("UNSUPPORTED_OPERATION", "不支持此图导出操作");
        using var input = new MemoryStream();
        await Console.OpenStandardInput().CopyToAsync(input);
        byte[] exportGraph = input.ToArray();
        byte[] exportHeader = Wire.One(exportGraph, 1);
        if (exportHeader.Length == 0)
            throw new BridgeException("INVALID_GRAPH", "无效节点图");
        if (args[0] == "gia")
        {
            byte[] gil = await File.ReadAllBytesAsync(args[1]);
            await File.WriteAllBytesAsync(args[2], GraphGia.Export(gil, exportGraph, args[3]));
            return;
        }
        var exportResult = ToJson(exportGraph);
        await File.WriteAllTextAsync(args[2], exportResult.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
    public static JsonObject ToJson(byte[] exportGraph)
    {
        byte[] exportHeader = Wire.One(exportGraph, 1);
        if (exportHeader.Length == 0)
            throw new BridgeException("INVALID_GRAPH", "无效节点图");
        return new JsonObject
        {
            ["format"] = "BeyondEditor.Graph",
            ["version"] = 1,
            ["name"] = Wire.Text(exportGraph, 2),
            ["family"] = Wire.Num(exportHeader, 2),
            ["id"] = Wire.Num(exportHeader, 5),
            ["nativeGraphBase64"] = Convert.ToBase64String(exportGraph),
            ["nodes"] = new JsonArray(Wire.Values(exportGraph, 3).Select(n => (JsonNode)Node(n)).ToArray()),
            ["comments"] = new JsonArray(Wire.Values(exportGraph, 5).Select(c => (JsonNode)Raw(c)).ToArray()),
            ["variables"] = new JsonArray(Wire.Values(exportGraph, 6).Select(c => (JsonNode)Raw(c)).ToArray())
        };
    }
    static JsonArray Raw(byte[] bytes) => new(Wire.Fields(bytes).Select(f => (JsonNode)(f.Type == 0
        ? new JsonObject { ["field"] = f.Number, ["wire"] = f.Type, ["uint"] = f.Value.ToString() }
        : new JsonObject { ["field"] = f.Number, ["wire"] = f.Type, ["base64"] = Convert.ToBase64String(f.Bytes!) })).ToArray());
    internal static JsonObject Node(byte[] node)
    {
        double Position(int field)
        {
            var bytes = Wire.One(node, field);
            return bytes.Length == 4 ? BitConverter.ToSingle(bytes) : 0;
        }
        return new JsonObject
        {
            ["id"] = Wire.Num(node, 1).ToString(),
            ["position"] = new JsonObject { ["x"] = Position(5), ["y"] = Position(6) },
            ["definition"] = new JsonArray(Wire.Values(node, 2).Select(h => (JsonNode)Instruction(h)).ToArray()),
            ["pins"] = new JsonArray(Wire.Values(node, 4).Select(p => (JsonNode)new JsonObject
            {
                ["keyBase64"] = Convert.ToBase64String(Wire.One(p, 1)),
                ["fields"] = Raw(p),
                ["links"] = new JsonArray(Wire.Values(p, 5).Select(l => (JsonNode)new JsonObject { ["nodeId"] = Wire.Num(l, 1).ToString(), ["linkBase64"] = Convert.ToBase64String(l) }).ToArray())
            }).ToArray()),
            ["recordBase64"] = Convert.ToBase64String(node)
        };
    }
    static JsonObject Instruction(byte[] bytes)
    {
        var r = new JsonObject();
        foreach (var f in Wire.Fields(bytes).Where(f => f.Type == 0))
            r[f.Number.ToString()] = f.Value.ToString();
        return r;
    }
}
