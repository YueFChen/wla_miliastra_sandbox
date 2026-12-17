using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Sandbox.Application;

public sealed class Bridge(bool trusted, string? workspace = null, bool online = false)
{
    static readonly HashSet<string> TransactionOperations = new(StringComparer.Ordinal) { "graph.create", "graph.rename", "graph.delete", "graph.replace", "node.move", "node.add", "node.instantiate", "node.replace", "node.remove", "pin.set", "pin.reset", "edge.connect", "edge.disconnect", "variable.add", "variable.replace", "variable.remove", "folder.create", "folder.rename", "folder.move", "folder.delete", "resource.move", "script.create", "script.rename", "script.write", "script.delete", "resource.replace", "mount.set", "mount.apply", "signal.apply" };
    static string Home => Environment.GetEnvironmentVariable("WLA_SANDBOX_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WLA", "MiliastraSandbox");
    static JsonObject Ok(JsonNode? data) => new() { ["status"] = "ok", ["data"] = data };
    static string Text(JsonObject p, string key) => p[key]?.GetValue<string>() ?? throw new BridgeException("INVALID_ARGUMENT", "缺少 " + key);
    static IEnumerable<string> Pipes() => Directory.EnumerateFiles(@"\\.\pipe\").Select(Path.GetFileName).Where(x => x != null)!;
    static string Offline(string session) => "WlaSandbox-" + session;
    static async Task<JsonObject> OfflineCall(string session, JsonObject request) => await PipeClient.CallAsync(Offline(session), request);

    void CheckPath(string path)
    {
        if (trusted)
            return;
        if (string.IsNullOrWhiteSpace(workspace))
            throw new BridgeException("WORKSPACE_REQUIRED", "MCP 需配置 MILIASTRA_WORKSPACE 工作副本目录");
        var root = Path.GetFullPath(workspace).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!Path.IsPathFullyQualified(path))
            throw new BridgeException("COPY_REQUIRED", "请传入副本绝对路径");
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new BridgeException("PATH_DENIED", "路径不在工作副本目录内");
        // Reject all links in the chain: lexical containment alone is insufficient.
        var current = Path.GetPathRoot(full)!;
        foreach (var part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new BridgeException("PATH_DENIED", "工作副本路径不能经过链接或重解析点");
        }
        string? folder = Path.GetDirectoryName(full), parent = folder == null ? null : Path.GetDirectoryName(folder);
        string stem = Path.GetFileNameWithoutExtension(full);
        if (!string.Equals(parent?.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
            !full.EndsWith(".gil", StringComparison.OrdinalIgnoreCase) || !Regex.IsMatch(stem, "^[0-9]+$") ||
            !Path.GetFileName(folder!).StartsWith(stem + "-", StringComparison.Ordinal) || !File.Exists(full))
            throw new BridgeException("COPY_REQUIRED", "请使用已登记的一级工作副本 GIL");
        string manifestPath = Path.Combine(folder!, "stage.json");
        if (!File.Exists(manifestPath) || (File.GetAttributes(manifestPath) & FileAttributes.ReparsePoint) != 0)
            throw new BridgeException("COPY_REQUIRED", "缺少副本清单");
        FileIdentity.RequireSingleLink(full);
        FileIdentity.RequireSingleLink(manifestPath);
        var manifest = JsonNode.Parse(File.ReadAllText(manifestPath))?.AsObject() ?? throw new BridgeException("COPY_REQUIRED", "副本清单无效");
        if (manifest["levelId"]?.ToString() != stem)
            throw new BridgeException("COPY_REQUIRED", "副本清单与关卡编号不一致");
        string? source = manifest["source"]?.GetValue<string>();
        string? digest = manifest["files"]?[Path.GetFileName(full)]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(source) || !Path.IsPathFullyQualified(source) ||
            string.Equals(Path.GetFullPath(source), full, StringComparison.OrdinalIgnoreCase) || digest == null || !Regex.IsMatch(digest, "^[0-9a-fA-F]{64}$"))
            throw new BridgeException("COPY_REQUIRED", "副本清单缺少来源或初始哈希");
        void VerifyTree(string dir)
        {
            foreach (string item in Directory.EnumerateFileSystemEntries(dir))
            {
                var attributes = File.GetAttributes(item);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new BridgeException("COPY_REQUIRED", "副本不能包含链接");
                if ((attributes & FileAttributes.Directory) != 0)
                    VerifyTree(item);
                else
                    FileIdentity.RequireSingleLink(item);
            }
        }
        VerifyTree(folder!);
    }

    async Task<JsonObject> Info(string session)
    {
        var reply = await OfflineCall(session, new JsonObject { ["action"] = "info" });
        if (reply["status"]?.ToString() == "ok")
        {
            var data = reply["data"]!.AsObject();
            if (data["backend"]?.ToString() != typeof(Bridge).Assembly.GetName().Version!.ToString(3) || data["protocol"]?.GetValue<int>() != 1)
                throw new BridgeException("BACKEND_MISMATCH", "宿主版本或协议不匹配");
            string? hostHome = data["home"]?.GetValue<string>();
            if (string.IsNullOrEmpty(hostHome) || !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(hostHome)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Home)), StringComparison.OrdinalIgnoreCase))
                throw new BridgeException("BACKEND_MISMATCH", "宿主属于其他沙箱目录");
            CheckPath(Text(data, "levelPath"));
            data["session"] = data["instance"]?.DeepClone();
            data["revision"] = reply["revision"]?.DeepClone();
            data["mode"] = (data["connections"]?.GetValue<int>() ?? 0) > 0 ? "wpf" : "headless";
        }
        return reply;
    }

    public async Task<JsonObject> InvokeAsync(string method, JsonObject p)
    {
        if (method == "session.list")
            method = "editor_sessions";
        if (method == "session.open")
            method = "editor_open";
        if (method == "session.attach")
            method = "editor_attach";
        if (method == "session.close")
            method = "editor_close";
        if (method == "editor.invoke")
            method = "editor_invoke";
        if (method == "editor_open")
        {
            string path = Path.GetFullPath(Text(p, "levelPath"));
            CheckPath(path);
            string digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
            string locks = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WLA", "MiliastraSandbox", "locks");
            Directory.CreateDirectory(locks);
            FileStream? lease = null;
            for (int i = 0; i < 900 && lease == null; i++)
            {
                try
                {
                    lease = new FileStream(Path.Combine(locks, digest + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException) { await Task.Delay(100); }
            }
            if (lease == null)
                throw new BridgeException("LAUNCH_BUSY", "等待关卡启动锁超时");
            await using (lease)
                return await InvokeAsync("editor_open_locked", p);
        }
        if (method is "validation.run" or "backup.list" or "backup.get" or "backup.create" or "backup.restore")
        {
            var info = await Info(Text(p, "session"));
            if (info["status"]?.ToString() != "ok")
                return info;
            var a = new JsonObject();
            foreach (var item in p.Where(x => x.Key is not ("session" or "expectedRevision" or "requestId")))
                a[item.Key] = item.Value?.DeepClone();
            var wrap = new JsonObject
            {
                ["session"] = p["session"]?.DeepClone(),
                ["operation"] = method,
                ["arguments"] = a,
                ["expectedRevision"] = p["expectedRevision"]?.DeepClone() ?? (method == "backup.create" ? info["revision"]?.DeepClone() : null),
                ["requestId"] = p["requestId"]?.DeepClone() ?? (method == "backup.create" ? Guid.NewGuid().ToString("N") : null)
            };
            var response = await InvokeAsync("editor_invoke", wrap);
            if (method == "backup.list" && response["status"]?.ToString() == "ok" && response["data"] is JsonObject d)
                d["backups"] = d["items"]?.DeepClone() ?? new JsonArray();
            return response;
        }
        switch (method)
        {
            case "editor.operations":
                {
                    string[] names = ["graph.list", "graph.get", "graph.create", "graph.rename", "graph.delete", "graph.replace", "graph.export", "graph.layout", "graph.undo", "graph.redo", "graph.save", "graph.comment.list", "graph.comment.create", "graph.comment.update", "graph.comment.delete", "node.move", "node.add", "node.instantiate", "node.replace", "node.remove", "pin.set", "pin.reset", "edge.connect", "edge.disconnect", "variable.add", "variable.replace", "variable.remove", "folder.create", "folder.rename", "folder.move", "folder.delete", "resource.move", "resource.replace", "resource.list", "resource.references", "mount.set", "mount.apply", "signal.list", "signal.references", "signal.apply", "script.create", "script.rename", "script.write", "script.delete", "asset.import", "backup.list", "backup.get", "backup.create", "backup.restore", "validation.run", "validation.open", "validation.get", "validation.refresh", "validation.jump", "validation.close", "ui.window", "ui.focus", "ui.selection", "ui.select", "ui.expand", "ui.collapse", "ui.open", "ui.locate", "ui.canvas.get", "ui.canvas.select"];
                    return Ok(new JsonObject { ["operations"] = new JsonArray(names.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()) });
                }
            case "editor.transaction":
                {
                    string session = Text(p, "session");
                    var info = await Info(session);
                    if (info["status"]?.ToString() != "ok")
                        return info;
                    var changes = p["changes"] as JsonArray ?? throw new BridgeException("INVALID_ARGUMENT", "缺少事务步骤");
                    if (changes.Count is < 1 or > 100)
                        throw new BridgeException("INVALID_ARGUMENT", "事务需要 1 至 100 个步骤");
                    foreach (var step in changes)
                    {
                        if (step is not JsonObject item || !TransactionOperations.Contains(item["operation"]?.ToString() ?? "") || item["arguments"] is not JsonObject)
                            throw new BridgeException("UNSUPPORTED_OPERATION", "事务包含不支持的步骤");
                    }
                    return await OfflineCall(session, new JsonObject
                    {
                        ["action"] = "transaction",
                        ["changes"] = changes.DeepClone(),
                        ["preview"] = p["preview"]?.DeepClone() ?? false,
                        ["expectedRevision"] = Text(p, "expectedRevision"),
                        ["requestId"] = Text(p, "requestId")
                    });
                }
            case "resource.list":
            case "resource.references":
                {
                    string session = Text(p, "session");
                    var info = await Info(session);
                    if (info["status"]?.ToString() != "ok")
                        return info;
                    var snapshot = await OfflineCall(session, new JsonObject { ["action"] = "snapshot", ["expectedRevision"] = info["revision"]?.DeepClone() });
                    if (snapshot["status"]?.ToString() != "ok")
                        return snapshot;
                    var items = new JsonArray();
                    var entries = new List<byte[]>();
                    foreach (var packet in snapshot["data"]!["packets"]!.AsArray().Where(x => x?["command"]?.GetValue<int>() == 1017))
                        foreach (byte[] group in Wire.Values(Convert.FromBase64String(packet!["body"]!.ToString()), 1))
                            entries.AddRange(Wire.Values(group, 3));
                    JsonObject Key(byte[] k) => new()
                    {
                        ["domain"] = Wire.Num(k, 1).ToString(),
                        ["kind"] = Wire.Num(k, 2).ToString(),
                        ["subtype"] = Wire.Num(k, 3).ToString(),
                        ["id"] = Wire.Num(k, 4).ToString()
                    };
                    string Identity(byte[] k) => string.Join("/", Enumerable.Range(1, 4).Select(i => Wire.Num(k, i)));
                    string? wanted = null;
                    if (method == "resource.references")
                    {
                        var k = p["key"]?.AsObject() ?? throw new BridgeException("INVALID_ARGUMENT", "缺少资源键");
                        wanted = string.Join("/", new[] { "domain", "kind", "subtype", "id" }.Select(x => Text(k, x)));
                    }
                    if (method == "resource.references" && (p["direction"]?.ToString() ?? "both") is not ("both" or "incoming" or "outgoing"))
                        throw new BridgeException("INVALID_ARGUMENT", "direction 必须为 both、incoming 或 outgoing");
                    var graphKeys = new Dictionary<(ulong, ulong), byte[]>();
                    foreach (byte[] doc in entries)
                        foreach (byte[] wrapper in Wire.Values(doc, 20))
                        {
                            byte[] h = Wire.One(Wire.One(Wire.One(wrapper, 1), 1), 1);
                            graphKeys[(Wire.Num(h, 2), Wire.Num(h, 5))] = Wire.One(doc, 1);
                        }
                    foreach (byte[] doc in entries)
                    {
                        byte[] key = Wire.One(doc, 1);
                        if (method == "resource.list")
                            items.Add(new JsonObject { ["key"] = Key(key), ["recordBase64"] = Convert.ToBase64String(doc) });
                        else
                        {
                            void AddReference(byte[] target, string field)
                            {
                                string direction = p["direction"]?.ToString() ?? "both";
                                if ((Identity(key) == wanted && direction is "both" or "outgoing") || (Identity(target) == wanted && direction is "both" or "incoming"))
                                    items.Add(new JsonObject { ["from"] = Key(key), ["to"] = Key(target), ["field"] = field });
                            }
                            foreach (byte[] reference in Wire.Values(doc, 2))
                                AddReference(reference, "document dependency");
                            foreach (byte[] wrapper in Wire.Values(doc, 14))
                                foreach (byte[] row in Wire.Values(wrapper, 1))
                                {
                                    if (Wire.Num(row, 2) != 4)
                                        continue;
                                    foreach (byte[] component in Wire.Values(row, 5))
                                    {
                                        if (Wire.Num(component, 1) != 3)
                                            continue;
                                        foreach (byte[] links in Wire.Values(component, 13))
                                            foreach (byte[] slot in Wire.Values(links, 1))
                                                foreach (byte[] reference in Wire.Values(slot, 1))
                                                    if (graphKeys.TryGetValue((Wire.Num(reference, 501), Wire.Num(reference, 2)), out var target))
                                                        AddReference(target, "mount.graph");
                                    }
                                }
                        }
                    }
                    return new JsonObject { ["status"] = "ok", ["session"] = session, ["revision"] = snapshot["revision"]?.DeepClone(), ["data"] = new JsonObject { ["items"] = items, ["total"] = items.Count, ["indexed"] = method == "resource.references" ? new JsonArray("document dependencies", "PlayerBP mount.graph") : null } };
                }
            case "data.compare":
                if (!trusted)
                    throw new BridgeException("PATH_DENIED", "数据包对比仅供可信本地调用");
                return DataQueries.Invoke(method, p, Home);
            case "assets.search":
            case "assets.audit":
            case "data.status":
            case "audio.bindings":
              case "visual.bindings":
            case "data.check_version":
            case "data.sources":
            case "sources.search":
            case "node.definition":
                return DataQueries.Invoke(method, p, Home);
            case "graph.get":
            case "graph.list":
                {
                    string session = Text(p, "session");
                    var info = await Info(session);
                    if (info["status"]?.ToString() != "ok")
                        return info;
                    if (p["expectedRevision"] != null && !string.Equals(p["expectedRevision"]!.ToString(), info["revision"]?.ToString(), StringComparison.OrdinalIgnoreCase))
                        throw new BridgeException("REVISION_CONFLICT", "关卡修订已变化");
                    string path = Text(info["data"]!.AsObject(), "levelPath");
                    byte[] bytes = await File.ReadAllBytesAsync(path);
                    string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
                    if (hash != info["revision"]?.ToString())
                        throw new BridgeException("REVISION_CONFLICT", "读取图目录期间关卡已变化");
                    if (bytes.Length < 24)
                        throw new BridgeException("INVALID_GIL", "关卡文件过短");
                    if (System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4)) != bytes.Length - 24)
                        throw new BridgeException("INVALID_GIL", "关卡容器长度无效");
                    byte[] root = bytes[20..^4];
                    var graphs = new JsonArray();
                    var wanted = p["graph"] as JsonObject ?? p;
                    foreach (int slot in new[] { 1, 4 })
                        foreach (byte[] row in Wire.Values(Wire.One(root, 10), slot))
                        {
                            byte[] graph = Wire.One(row, 1), header = Wire.One(graph, 1);
                            if (header.Length == 0)
                                continue;
                            if (method == "graph.get" && wanted["family"]?.ToString() == Wire.Num(header, 2).ToString() && wanted["id"]?.ToString() == Wire.Num(header, 5).ToString())
                            {
                                var nodes = Wire.Values(graph, 3).Select(GraphHelper.Node).ToArray();
                                var data = new JsonObject
                                {
                                    ["name"] = Wire.Text(graph, 2),
                                    ["family"] = Wire.Num(header, 2).ToString(),
                                    ["id"] = Wire.Num(header, 5).ToString(),
                                    ["recordBase64"] = Convert.ToBase64String(row),
                                    ["items"] = new JsonArray(nodes.Select(n => (JsonNode)n).ToArray()),
                                    ["total"] = nodes.Length,
                                    ["variables"] = new JsonArray(Wire.Values(graph, 6).Select(v => (JsonNode)JsonValue.Create(Convert.ToBase64String(v))!).ToArray()),
                                    ["edges"] = new JsonArray(Wire.Values(graph, 4).Select(v => (JsonNode)JsonValue.Create(Convert.ToBase64String(v))!).ToArray())
                                };
                                return new JsonObject { ["status"] = "ok", ["session"] = session, ["revision"] = hash, ["data"] = data };
                            }
                            if (slot == 1 || p["includeCompound"]?.GetValue<bool>() == true)
                                graphs.Add(new JsonObject { ["family"] = Wire.Num(header, 2).ToString(), ["id"] = Wire.Num(header, 5).ToString(), ["name"] = Wire.Text(graph, 2), ["kind"] = slot == 1 ? "ordinary" : "compound" });
                        }
                    if (method == "graph.get")
                        throw new BridgeException("NOT_FOUND", "未找到节点图");
                    return new JsonObject { ["status"] = "ok", ["session"] = session, ["revision"] = hash, ["data"] = new JsonObject { ["graphs"] = graphs } };
                }
            case "signal.list":
            case "signal.references":
                {
                    string session = Text(p, "session"), name = method == "signal.references" ? Text(p, "name") : "";
                    var info = await Info(session);
                    if (info["status"]?.ToString() != "ok")
                        return info;
                    var snapshot = await OfflineCall(session, new JsonObject { ["action"] = "snapshot", ["expectedRevision"] = info["revision"]?.DeepClone() });
                    if (snapshot["status"]?.ToString() != "ok")
                        return snapshot;
                    var docs = new List<byte[]>();
                    foreach (var packet in snapshot["data"]!["packets"]!.AsArray().Where(x => x?["command"]?.GetValue<int>() == 1017))
                        foreach (byte[] group in Wire.Values(Convert.FromBase64String(packet!["body"]!.ToString()), 1))
                            docs.AddRange(Wire.Values(group, 3));
                    byte[]? signalDoc = docs.FirstOrDefault(d => { byte[] k = Wire.One(d, 1); return Wire.Num(k, 2) == 300 && Wire.Num(k, 3) == 1 && Wire.Num(k, 4) == 1073741825; });
                    if (signalDoc == null && method == "signal.list")
                        return Ok(new JsonObject { ["items"] = new JsonArray(), ["total"] = 0 });
                    if (signalDoc == null)
                        throw new BridgeException("NOT_FOUND", "本关没有信号文档");
                    var all = Wire.Values(Wire.One(Wire.One(signalDoc, 24), 1), 3).ToArray();
                    if (method == "signal.list")
                        return new JsonObject { ["status"] = "ok", ["session"] = session, ["revision"] = snapshot["revision"]?.DeepClone(), ["data"] = new JsonObject { ["items"] = new JsonArray(all.Select(r => (JsonNode)new JsonObject { ["name"] = Wire.Text(r, 3), ["revision"] = Wire.Num(r, 6).ToString() }).ToArray()), ["total"] = all.Length } };
                    var entries = all.Where(r => Wire.Text(r, 3) == name).ToArray();
                    if (entries.Length != 1)
                        throw new BridgeException(entries.Length == 0 ? "NOT_FOUND" : "AMBIGUOUS_SIGNAL", "信号不存在或名称重复");
                    byte[] signal = entries[0];
                    var roles = new Dictionary<string, string>();
                    string Identity(byte[] key) => string.Join("/", Enumerable.Range(1, 5).Select(i => Wire.Num(key, i)));
                    foreach (var (slot, role) in new[] { (1, "sender"), (2, "listener"), (7, "client"), (9, "script") })
                        foreach (byte[] key in Wire.Values(signal, slot))
                            roles[Identity(key)] = role;
                    if (!Wire.Values(signal, 9).Any())
                    {
                        ulong senderId = Wire.Num(Wire.One(signal, 1), 5);
                        var definition = docs.FirstOrDefault(d => { byte[] k = Wire.One(d, 1); return Wire.Num(k, 2) == 23 && Wire.Num(k, 3) == 0 && Wire.Num(k, 4) == senderId; });
                        if (definition != null)
                            foreach (byte[] wrapper in Wire.Values(definition, 21))
                                foreach (byte[] row in Wire.Values(wrapper, 1))
                                    foreach (byte[] metadata in Wire.Values(Wire.One(row, 1), 107))
                                        foreach (byte[] payload in Wire.Values(metadata, 101))
                                            foreach (byte[] script in Wire.Values(payload, 4))
                                            {
                                                ulong id = Wire.Num(script, 5);
                                                if (docs.Any(d => { byte[] key = Wire.One(d, 1); return Wire.Num(key, 2) == 23 && Wire.Num(key, 3) == 0 && Wire.Num(key, 4) == id; }))
                                                    roles[Identity(script)] = "script";
                                            }
                    }
                    var references = new JsonArray();
                    foreach (byte[] doc in docs)
                        foreach (byte[] wrapper in Wire.Values(doc, 20))
                        {
                            byte[] row = Wire.One(wrapper, 1), graph = Wire.One(row, 1), header = Wire.One(graph, 1);
                            foreach (byte[] node in Wire.Values(graph, 3))
                                if (roles.TryGetValue(Identity(Wire.One(node, 2)), out string? role))
                                    references.Add(new JsonObject { ["family"] = Wire.Num(header, 2).ToString(), ["id"] = Wire.Num(header, 5).ToString(), ["graphName"] = Wire.Text(graph, 2), ["nodeId"] = Wire.Num(node, 1).ToString(), ["role"] = role });
                        }
                    return new JsonObject { ["status"] = "ok", ["session"] = session, ["revision"] = snapshot["revision"]?.DeepClone(), ["data"] = new JsonObject { ["name"] = name, ["signalRevision"] = Wire.Num(signal, 6).ToString(), ["references"] = references, ["total"] = references.Count } };
                }
            case "diagnostics.logs":
                {
                    var info = await Info(Text(p, "session"));
                    if (info["status"]?.ToString() != "ok")
                        return info;
                    int pid = info["data"]!["pid"]!.GetValue<int>();
                    string directory = Path.Combine(Home, "logs");
                    var logs = new JsonArray();
                    if (Directory.Exists(directory))
                        foreach (string f in Directory.EnumerateFiles(directory, "NativeSession-*-" + pid + ".*.log").OrderByDescending(File.GetLastWriteTimeUtc).Take(4))
                        {
                            using var stream = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                            if (stream.Length > 262144)
                                stream.Seek(-262144, SeekOrigin.End);
                            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
                            logs.Add(new JsonObject { ["name"] = Path.GetFileName(f), ["text"] = await reader.ReadToEndAsync() });
                        }
                    return Ok(new JsonObject { ["logs"] = logs });
                }
            case "environment.get":
                {
                    string dll = Path.Combine(Home, "editor", "BeyondEditor.dll");
                    string profile = Path.Combine(AppContext.BaseDirectory, "canvas", "editor-profile.json");
                    bool editorReady = false, dataReady = false;
                    string? editorVersion = null, message = null;
                    try
                    {
                        byte[] profileBytes = await File.ReadAllBytesAsync(profile);
                        var metadata = JsonNode.Parse(System.Text.Encoding.UTF8.GetString(profileBytes).TrimStart('\uFEFF'))!.AsObject();
                        using var input = File.OpenRead(dll);
                        var digest = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(input));
                        editorReady = Miliastra.Data.SupportedProfile.Matches(profileBytes) && digest == Miliastra.Data.SupportedProfile.EditorDllMd5;
                        if (editorReady)
                            editorVersion = metadata["testedVersion"]?.ToString();
                        else
                            message = "编辑器指纹与版本配置不匹配";
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { message = "编辑器或版本配置不可用：" + e.Message; }
                    try
                    {
                        _ = Miliastra.Data.DataPack.LoadSupported(Path.Combine(Home, "data", "current"));
                        dataReady = true;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { message = (message == null ? "" : message + "；") + "数据不可用：" + e.Message; }
                    string gameFile = Path.Combine(Home, "game-path.txt");
                    return Ok(new JsonObject
                    {
                        ["version"] = typeof(Bridge).Assembly.GetName().Version!.ToString(3),
                        ["home"] = Home,
                        ["editorReady"] = editorReady,
                        ["editorVersion"] = editorVersion,
                        ["dataReady"] = dataReady,
                        ["gamePath"] = File.Exists(gameFile) ? (await File.ReadAllTextAsync(gameFile)).Trim() : null,
                        ["message"] = message
                    });
                }
            case "workspace.create":
                {
                    if (!trusted)
                        throw new BridgeException("PATH_DENIED", "创建工作副本仅供可信本地调用");
                    string source = Path.GetFullPath(Text(p, "levelPath"));
                    if (!File.Exists(source) || !source.EndsWith(".gil", StringComparison.OrdinalIgnoreCase))
                        throw new BridgeException("INVALID_ARGUMENT", "关卡必须是现有 GIL 文件");
                    if (!Regex.IsMatch(Path.GetFileNameWithoutExtension(source), "^[0-9]+$"))
                        throw new BridgeException("INVALID_ARGUMENT", "关卡文件名必须是数字编号");
                    byte[] original = await File.ReadAllBytesAsync(source);
                    if (original.Length < 24 || System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(16, 4)) != original.Length - 24 ||
                        Wire.Num(original[20..^4], 1).ToString() != Path.GetFileNameWithoutExtension(source))
                        throw new BridgeException("INVALID_GIL", "关卡编号或容器格式与文件名不匹配");
                    string directory = Path.Combine(Home, "workspaces", Path.GetFileNameWithoutExtension(source) + "-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(directory);
                    var hashes = new JsonObject();
                    void CopyFile(string from, string to)
                    {
                        if ((File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0)
                            throw new BridgeException("PATH_DENIED", "源文件不能是链接");
                        File.Copy(from, to);
                        using var a = File.OpenRead(from);
                        using var b = File.OpenRead(to);
                        var first = System.Security.Cryptography.SHA256.HashData(a);
                        var second = System.Security.Cryptography.SHA256.HashData(b);
                        if (!first.AsSpan().SequenceEqual(second))
                            throw new BridgeException("COPY_FAILED", "副本哈希不一致");
                        hashes[Path.GetRelativePath(directory, to)] = Convert.ToHexStringLower(first);
                    }
                    void CopyTree(string from, string to)
                    {
                        if ((File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0)
                            throw new BridgeException("PATH_DENIED", "Lua 目录不能是链接");
                        Directory.CreateDirectory(to);
                        foreach (string f in Directory.EnumerateFiles(from))
                            CopyFile(f, Path.Combine(to, Path.GetFileName(f)));
                        foreach (string d in Directory.EnumerateDirectories(from))
                            CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
                    }
                    string target = Path.Combine(directory, Path.GetFileName(source));
                    CopyFile(source, target);
                    if (hashes[Path.GetFileName(source)]?.ToString() != Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(original)))
                        throw new BridgeException("REVISION_CONFLICT", "复制期间源关卡已变化");
                    foreach (string suffix in new[] { ".comments.json", ".logsettings.pb" })
                        if (File.Exists(source + suffix))
                            CopyFile(source + suffix, target + suffix);
                    string lua = Path.Combine(Path.GetDirectoryName(source)!, "external_lua_file");
                    if (Directory.Exists(lua))
                        CopyTree(lua, Path.Combine(directory, "external_lua_file"));
                    await File.WriteAllTextAsync(Path.Combine(directory, "stage.json"), new JsonObject { ["source"] = source, ["levelId"] = long.Parse(Path.GetFileNameWithoutExtension(source)), ["files"] = hashes }.ToJsonString());
                    return Ok(new JsonObject { ["levelPath"] = target, ["sourcePath"] = source });
                }
            case "environment.setup":
            case "online.start":
                {
                    if (!trusted)
                        throw new BridgeException("PATH_DENIED", "此操作仅供可信本地调用");
                    string script = Path.Combine(AppContext.BaseDirectory, method == "environment.setup" ? "setup.ps1" : "online.ps1");
                    if (!File.Exists(script))
                        throw new BridgeException("SCRIPT_NOT_FOUND", "缺少 " + Path.GetFileName(script));
                    if (method == "online.start")
                    {
                        string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
                        using var child = DetachedProcess.Start(ps, "-NoProfile", "-File", script, "-HomeRoot", Home);
                        await child.WaitForExitAsync();
                        if (child.ExitCode != 0)
                            throw new BridgeException("LAUNCH_FAILED", "在线启动脚本失败，退出码 " + child.ExitCode);
                        return Ok(new JsonObject { ["started"] = true });
                    }
                    var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    foreach (string arg in new[] { "-NoProfile", "-File", script, "-HomeRoot", Home })
                        start.ArgumentList.Add(arg);
                    if (method == "environment.setup")
                    {
                        start.ArgumentList.Add("-GameRoot");
                        start.ArgumentList.Add(Text(p, "gamePath"));
                    }
                    if (method == "environment.setup" && p["dataPack"] != null)
                    {
                        start.ArgumentList.Add("-DataPack");
                        start.ArgumentList.Add(Text(p, "dataPack"));
                    }
                    using var process = Process.Start(start) ?? throw new BridgeException("LAUNCH_FAILED", "脚本启动失败");
                    var stdout = process.StandardOutput.ReadToEndAsync();
                    var stderr = process.StandardError.ReadToEndAsync();
                    await process.WaitForExitAsync();
                    if (process.ExitCode != 0)
                        throw new BridgeException("LAUNCH_FAILED", await stderr);
                    return Ok(new JsonObject { ["output"] = await stdout });
                }
            case "editor_sessions":
                {
                    var list = new JsonArray();
                    foreach (string name in Pipes().Where(n => Regex.IsMatch(n, @"^WlaSandbox-[0-9a-f]{32}$")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
                    {
                        try
                        {
                            var result = await Info(name[11..]);
                            if (result["status"]?.ToString() == "ok")
                            {
                                var data = result["data"]!.DeepClone().AsObject();
                                data["session"] = data["instance"]?.DeepClone();
                                data["mode"] = (data["connections"]?.GetValue<int>() ?? 0) > 0 ? "wpf" : "headless";
                                data["revision"] = result["revision"]?.DeepClone();
                                list.Add(data);
                            }
                        }
                        catch (Exception e) when (e is BridgeException or IOException) { }
                    }
                    return Ok(new JsonObject { ["sessions"] = list });
                }
            case "editor_attach":
                return await Info(Text(p, "session"));
            case "editor_open_locked":
                {
                    string path = Path.GetFullPath(Text(p, "levelPath"));
                    CheckPath(path);
                    if (!File.Exists(path) || !path.EndsWith(".gil", StringComparison.OrdinalIgnoreCase))
                        throw new BridgeException("INVALID_ARGUMENT", "关卡必须是现有 GIL 文件");
                    var onlinePipes = Pipes().Where(n => Regex.IsMatch(n, @"^MiliastraOnline-[0-9]{1,10}$")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    foreach (string online in onlinePipes)
                    {
                        JsonObject state;
                        try
                        {
                            state = await PipeClient.CallAsync(online, new JsonObject { ["Action"] = "session.info" });
                        }
                        catch (BridgeException) { throw new BridgeException("ONLINE_UNVERIFIED", "无法核验当前在线会话的关卡路径"); }
                        string? active = state["levelPath"]?.GetValue<string>();
                        if (string.IsNullOrEmpty(active))
                            throw new BridgeException("ONLINE_UNVERIFIED", "当前在线会话未提供可核验的关卡路径");
                        if (string.Equals(Path.GetFullPath(active), path, StringComparison.OrdinalIgnoreCase))
                            throw new BridgeException("ONLINE_CONFLICT", "游戏正在编辑该关卡");
                    }
                    if (onlinePipes.Length == 0 && Process.GetProcessesByName("YuanShen").Length > 0)
                    {
                        try
                        {
                            new Bridge(false, workspace).CheckPath(path);
                        }
                        catch (Exception e) when (e is BridgeException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                        {
                            throw new BridgeException("ONLINE_UNVERIFIED", "游戏正在运行且没有可核验的在线会话，请使用独立工作副本");
                        }
                    }
                    var sessions = await InvokeAsync("editor_sessions", new());
                    var found = sessions["data"]!["sessions"]!.AsArray().Where(n => string.Equals(n?["levelPath"]?.ToString(), path, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (found.Length > 1)
                        throw new BridgeException("AMBIGUOUS_SESSION", "同一关卡有多个宿主");
                    bool wpf = p["openWpf"]?.GetValue<bool>() ?? trusted;
                    if (found.Length == 1 && (!wpf || (found[0]?["connections"]?.GetValue<int>() ?? 0) > 0))
                        return await Info(found[0]!["instance"]!.ToString());
                    if (wpf)
                    {
                        string script = Path.Combine(AppContext.BaseDirectory, "launch.ps1");
                        if (!File.Exists(script))
                            throw new BridgeException("SCRIPT_NOT_FOUND", "发布目录缺少 launch.ps1");
                        var launchArgs = new List<string> { "-NoProfile", "-File", script, "-LevelPath", path, "-HomeRoot", Home };
                        if (found.Length == 1)
                        {
                            launchArgs.Add("-Port");
                            launchArgs.Add(found[0]!["port"]!.ToString());
                        }
                        string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
                        using var child = DetachedProcess.Start(ps, launchArgs.ToArray());
                        await child.WaitForExitAsync();
                        if (child.ExitCode != 0)
                            throw new BridgeException("LAUNCH_FAILED", "WPF 启动脚本失败，退出码 " + child.ExitCode);
                        var current = await InvokeAsync("editor_sessions", new());
                        var row = current["data"]!["sessions"]!.AsArray().FirstOrDefault(n => string.Equals(n?["levelPath"]?.ToString(), path, StringComparison.OrdinalIgnoreCase));
                        if (row == null)
                            throw new BridgeException("LAUNCH_FAILED", "未发现 WPF 宿主");
                        return await Info(row["instance"]!.ToString());
                    }
                    string exe = Path.Combine(AppContext.BaseDirectory, "NativeSession.exe");
                    if (!File.Exists(exe))
                        throw new BridgeException("HOST_NOT_FOUND", "发布目录缺少 NativeSession.exe");
                    Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", Home);
                    Environment.SetEnvironmentVariable("BEYOND_SESSION_LOGS", Path.Combine(Home, "logs"));
                    using var process = DetachedProcess.Start(exe, path, "0");
                    for (int i = 0; i < 120; i++)
                    {
                        await Task.Delay(100);
                        var list = await InvokeAsync("editor_sessions", new());
                        var match = list["data"]!["sessions"]!.AsArray().FirstOrDefault(n => string.Equals(n?["levelPath"]?.ToString(), path, StringComparison.OrdinalIgnoreCase));
                        if (match != null)
                            return await Info(match["instance"]!.ToString());
                        if (process.HasExited && i > 20)
                            throw new BridgeException("LAUNCH_FAILED", "宿主提前退出，且未发现可复用会话");
                    }
                    throw new BridgeException("LAUNCH_FAILED", "未发现新宿主管道");
                }
            case "editor_close":
            case "editor_invoke":
                {
                    string session = Text(p, "session");
                    var info = await Info(session);
                    if (info["status"]?.ToString() != "ok")
                        return info;
                    string action = method == "editor_close" ? "close" : Text(p, "operation");
                    if (method == "editor_invoke" && action == "close")
                        throw new BridgeException("UNSUPPORTED_OPERATION", "请使用 session.close");
                    var args = p["arguments"]?.DeepClone().AsObject() ?? new JsonObject();
                    bool safeImport = false;
                    bool ContainsVideoPath(JsonNode? node) => node switch
                    {
                        JsonObject o => o.Any(kv => kv.Key.Equals("videoPath", StringComparison.OrdinalIgnoreCase) && kv.Value != null || ContainsVideoPath(kv.Value)),
                        JsonArray a => a.Any(ContainsVideoPath),
                        _ => false
                    };
                    if (!trusted && action.StartsWith("graph.comment.", StringComparison.Ordinal) && ContainsVideoPath(args))
                        throw new BridgeException("PATH_DENIED", "MCP 图注不接受本地视频路径");
                    if (action is "signal.list" or "signal.references" or "resource.list" or "resource.references" or "graph.list" or "graph.get")
                    {
                        args["session"] = session;
                        if (p["expectedRevision"] != null)
                            args["expectedRevision"] = p["expectedRevision"]!.DeepClone();
                        return await InvokeAsync(action, args);
                    }
                    if (args.ContainsKey("action") || args.ContainsKey("expectedRevision") || args.ContainsKey("requestId"))
                        throw new BridgeException("INVALID_ARGUMENT", "操作参数包含保留字段");
                    if (action == "asset.import")
                    {
                        string source = Text(args, "packagePath");
                        if (!Path.IsPathFullyQualified(source) || !File.Exists(source))
                            throw new BridgeException("INVALID_ARGUMENT", "资产包路径必须是现有绝对路径");
                        source = Path.GetFullPath(source);
                        string stage = Path.GetDirectoryName(Text(info["data"]!.AsObject(), "levelPath"))!;
                        if (!trusted && !source.StartsWith(stage.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            throw new BridgeException("PATH_DENIED", "资产包必须在当前工作副本内");
                        string current = Path.GetPathRoot(source)!;
                        foreach (string part in source[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                        {
                            current = Path.Combine(current, part);
                            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                                throw new BridgeException("PATH_DENIED", "资产包路径不能经过链接");
                        }
                        FileIdentity.RequireSingleLink(source);
                        byte[] contents = await File.ReadAllBytesAsync(source);
                        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(contents));
                        string directory = Path.Combine(Home, "data", "blobs");
                        Directory.CreateDirectory(directory);
                        string blob = Path.Combine(directory, hash);
                        if (!File.Exists(blob))
                        {
                            try
                            {
                                await using var stream = new FileStream(blob, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                                await stream.WriteAsync(contents);
                            }
                            catch (IOException) when (File.Exists(blob)) { }
                        }
                        if ((File.GetAttributes(blob) & FileAttributes.ReparsePoint) != 0)
                            throw new BridgeException("PATH_DENIED", "资产 blob 不能是链接");
                        FileIdentity.RequireSingleLink(blob);
                        if (Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(blob))) != hash)
                            throw new BridgeException("INVALID_BLOB", "资产包哈希不匹配");
                        var catalog = await OfflineCall(session, new JsonObject { ["action"] = "catalog" });
                        if (catalog["status"]?.ToString() != "ok")
                            return catalog;
                        args = new JsonObject { ["sha256"] = hash, ["uploaded"] = true, ["catalogRevision"] = catalog["data"]!["catalogRevision"]?.DeepClone() };
                        action = "import";
                        safeImport = true;
                    }
                    if (action == "graph.export")
                    {
                        string destination = Text(args, "destination");
                        if (!Path.IsPathFullyQualified(destination))
                            throw new BridgeException("INVALID_ARGUMENT", "导出路径必须是绝对路径");
                        destination = Path.GetFullPath(destination);
                        string stage = Path.GetDirectoryName(Text(info["data"]!.AsObject(), "levelPath"))!;
                        if (!trusted && !destination.StartsWith(stage.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            throw new BridgeException("PATH_DENIED", "导出路径必须在当前工作副本目录内");
                        string? dir = Path.GetDirectoryName(destination);
                        if (dir == null || !Directory.Exists(dir))
                            throw new BridgeException("INVALID_ARGUMENT", "导出目录不存在");
                        string current = Path.GetPathRoot(dir)!;
                        foreach (string part in dir[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                        {
                            current = Path.Combine(current, part);
                            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                                throw new BridgeException("PATH_DENIED", "导出目录不能经过链接");
                        }
                        if (File.Exists(destination) || Directory.Exists(destination))
                            throw new BridgeException("ALREADY_EXISTS", "导出目标已存在");
                        string extension = Path.GetExtension(destination).ToLowerInvariant();
                        if (extension is ".json" or ".gia")
                        {
                            if (Text(p, "expectedRevision") != info["revision"]?.ToString())
                                throw new BridgeException("REVISION_CONFLICT", "关卡修订已变化");
                            _ = Text(p, "requestId");
                            var graph = await InvokeAsync("graph.get", new JsonObject { ["session"] = session, ["family"] = args["family"]?.DeepClone(), ["id"] = args["id"]?.DeepClone() });
                            if (graph["revision"]?.ToString() != info["revision"]?.ToString())
                                throw new BridgeException("REVISION_CONFLICT", "读取期间关卡已变化");
                            byte[] record = Convert.FromBase64String(graph["data"]!["recordBase64"]!.ToString()), raw = Wire.One(record, 1);
                            byte[] output;
                            if (extension == ".json")
                                output = System.Text.Encoding.UTF8.GetBytes(GraphHelper.ToJson(raw).ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                            else
                            {
                                byte[] gil = await File.ReadAllBytesAsync(Text(info["data"]!.AsObject(), "levelPath"));
                                if (Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(gil)) != info["revision"]?.ToString())
                                    throw new BridgeException("REVISION_CONFLICT", "读取期间关卡已变化");
                                output = GraphGia.Export(gil, raw, Path.GetFileName(destination));
                            }
                            await using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                            await file.WriteAsync(output);
                            return new JsonObject { ["status"] = "ok", ["session"] = session, ["revision"] = info["revision"]?.DeepClone(), ["data"] = new JsonObject { ["path"] = destination, ["sha256"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(output)), ["size"] = output.Length } };
                        }
                        if (extension != ".png")
                            throw new BridgeException("INVALID_ARGUMENT", "支持 JSON、GIA 或 PNG");
                        args["destination"] = destination;
                    }
                    if (TransactionOperations.Contains(action))
                    {
                        var change = new JsonObject { ["operation"] = action, ["arguments"] = args };
                        args = new JsonObject { ["changes"] = new JsonArray(change), ["preview"] = p["preview"]?.DeepClone() ?? false };
                        action = "transaction";
                    }
                    else if (!trusted && !(action == "import" && safeImport) && action is not ("close" or "snapshot" or "validation.run" or "validation.open" or "validation.get" or "validation.refresh" or "validation.jump" or "validation.close" or "backup.list" or "backup.get" or "backup.create" or "backup.restore" or "ui.window" or "ui.focus" or "ui.selection" or "ui.select" or "ui.expand" or "ui.collapse" or "ui.open" or "ui.locate" or "ui.canvas.get" or "ui.canvas.select" or "graph.layout" or "graph.undo" or "graph.redo" or "graph.save" or "graph.comment.list" or "graph.comment.create" or "graph.comment.update" or "graph.comment.delete" or "graph.export"))
                        throw new BridgeException("PATH_DENIED", "MCP 不允许此通用操作；请使用受限操作入口");
                    args["action"] = action;
                    if (p["expectedRevision"] != null)
                        args["expectedRevision"] = p["expectedRevision"]!.DeepClone();
                    if (p["requestId"] != null)
                        args["requestId"] = p["requestId"]!.DeepClone();
                    return await OfflineCall(session, args);
                }
            case "online_sessions":
            case "online.sessions":
                {
                    if (!trusted && !online)
                        throw new BridgeException("PATH_DENIED", "在线会话需显式启用 --online");
                    var rows = new JsonArray();
                    foreach (var name in Pipes().Where(n => Regex.IsMatch(n, @"^MiliastraOnline-[0-9]{1,10}$")))
                        try
                        {
                            rows.Add(await PipeClient.CallAsync(name, new JsonObject { ["Action"] = "session.info" }));
                        }
                        catch (BridgeException) { }
                    return Ok(new JsonObject { ["sessions"] = rows });
                }
            case "online_invoke":
            case "online.invoke":
                {
                    if (!trusted && !online)
                        throw new BridgeException("PATH_DENIED", "在线会话需显式启用 --online");
                    int pid = p["pid"]?.GetValue<int>() ?? throw new BridgeException("INVALID_ARGUMENT", "缺少 pid");
                    string session = Text(p, "session"), action = Text(p, "operation");
                    if (pid <= 0 || !Regex.IsMatch(session, "^[0-9a-f]{32}$"))
                        throw new BridgeException("INVALID_ARGUMENT", "无效在线会话");
                    string[] allowed = ["get", "set", "ui.open", "ui.locate", "validation.open", "validation.get", "validation.refresh", "validation.jump", "validation.close", "graph.layout", "graph.undo", "graph.redo", "graph.comment.list", "graph.comment.create", "graph.comment.update", "graph.comment.delete", "graph.export", "graph.save"];
                    if (!allowed.Contains(action))
                        throw new BridgeException("UNSUPPORTED_OPERATION", "不支持此在线操作");
                    var a = p["arguments"]?.DeepClone().AsObject() ?? new JsonObject();
                    var result = await PipeClient.CallAsync("MiliastraOnline-" + pid, new JsonObject { ["Action"] = action, ["Session"] = session, ["Canvas"] = a["canvas"]?.DeepClone(), ["Nodes"] = a["nodes"]?.DeepClone(), ["Arguments"] = a });
                    if (result["error"] != null)
                        throw new BridgeException("ONLINE_ERROR", result["error"]!.ToString());
                    return Ok(result);
                }
            default:
                throw new BridgeException("METHOD_NOT_FOUND", "未知方法：" + method);
        }
    }
}
