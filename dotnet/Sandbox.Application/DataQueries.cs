using System.Text.Json;
using System.Text.Json.Nodes;
using Miliastra.Assets;
using Miliastra.Data;

namespace Sandbox.Application;

internal static class DataQueries
{
    static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    static JsonNode? Json(object? value) => JsonSerializer.SerializeToNode(value, Options);
    static void Keys(JsonObject p, params string[] allowed)
    {
        if (p.Any(x => !allowed.Contains(x.Key)))
            throw new BridgeException("INVALID_ARGUMENT", "存在未知参数");
    }
    static string? String(JsonObject p, string key)
    {
        if (!p.ContainsKey(key))
            return null;
        if (p[key] is JsonValue v && v.TryGetValue<string>(out var s))
            return s;
        throw new BridgeException("INVALID_ARGUMENT", key + " 必须是字符串");
    }
    static int Integer(JsonObject p, string key, int fallback, int min, int max)
    {
        if (!p.ContainsKey(key))
            return fallback;
        if (p[key] is JsonValue v && v.TryGetValue<int>(out var n) && n >= min && n <= max)
            return n;
        throw new BridgeException("INVALID_ARGUMENT", key + " 超出范围或不是整数");
    }
    static bool Boolean(JsonObject p, string key)
    {
        if (!p.ContainsKey(key))
            return false;
        if (p[key] is JsonValue v && v.TryGetValue<bool>(out var b))
            return b;
        throw new BridgeException("INVALID_ARGUMENT", key + " 必须是布尔值");
    }
    private sealed record SourceItem(string Id, string Type, string? Name, int? Kind,
        long? ModelId, IReadOnlyList<long>? GraphFamilies);
    private sealed record SourceSearch(string Type, string Query, int Limit);

    private static string? ReadGameRoot(string home)
    {
        string pathFile = Path.Combine(home, "game-path.txt");
        FileAttributes attributes;
        try { attributes = File.GetAttributes(pathFile); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException("Invalid configuration file");
        FileIdentity.RequireSingleLink(pathFile);
        using var stream = File.OpenRead(pathFile);
        byte[] buffer = new byte[65537];
        int length = 0, read;
        while (length < buffer.Length && (read = stream.Read(buffer, length, buffer.Length - length)) > 0)
            length += read;
        if (length > 65536) throw new InvalidDataException("Configuration too large");
        using var reader = new StreamReader(new MemoryStream(buffer, 0, length));
        return reader.ReadToEnd().Trim();
    }

    private static EditorSources LoadEditorSources(string home)
    {
        try
        {
            return EditorSources.Load(ReadGameRoot(home) ?? throw new InvalidDataException("Missing configuration"));
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or JsonException or BridgeException)
        {
            throw new BridgeException("SOURCE_UNAVAILABLE", "无法读取已配置的游戏数据，请检查游戏目录和安装完整性。");
        }
    }

    private static JsonObject InspectSources(JsonObject parameters, string home)
    {
        Keys(parameters);
        var sources = LoadEditorSources(home);
        string current = Path.Combine(home, "data", "current");
        DataPack? baseline;
        try
        {
            baseline = Directory.Exists(current) || File.Exists(current) ? DataPack.LoadSupported(current) : null;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or JsonException)
        {
            throw new BridgeException("INVALID_DATA_PACK", "当前数据包无效，请重新部署已核验的数据包。");
        }
        return new()
        {
            ["status"] = "ok",
            ["data"] = Json(EditorBinding.Inspect(sources, baseline))
        };
    }

    private static SourceSearch ParseSourceSearch(JsonObject parameters)
    {
        Keys(parameters, "type", "query", "limit");
        string? type = String(parameters, "type");
        string query = String(parameters, "query") ?? "";
        if (type is not ("node_definition" or "object") || query.Length > 128)
            throw new BridgeException("INVALID_ARGUMENT", "查询类型或内容无效");
        return new(type, query, Integer(parameters, "limit", 20, 1, 100));
    }

    private static JsonObject SearchSources(JsonObject parameters, string home)
    {
        var search = ParseSourceSearch(parameters);
        var sources = LoadEditorSources(home);
        IEnumerable<SourceItem> candidates = search.Type == "node_definition"
            ? NodeCatalog.Parse(sources.NodeJson).Nodes.Select(node =>
                new SourceItem(node.Id, search.Type, node.Name, null, null, node.GraphFamilies))
            : sources.Prefabs.Values.Select(prefab =>
                new SourceItem(prefab.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), search.Type,
                    null, prefab.Kind, prefab.ModelId, null));
        var matching = candidates.Where(item =>
            item.Id.Contains(search.Query, StringComparison.OrdinalIgnoreCase) ||
            (item.Name?.Contains(search.Query, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (item.ModelId?.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains(search.Query, StringComparison.OrdinalIgnoreCase) ?? false)).ToArray();
        var items = matching.OrderByDescending(item => item.Id == search.Query)
            .ThenBy(item => item.Id, StringComparer.Ordinal).Take(search.Limit);
        return new()
        {
            ["status"] = "ok",
            ["data"] = new JsonObject
            {
                ["version"] = sources.EditorVersion,
                ["sourceSha256"] = sources.SourceSha256,
                ["total"] = matching.Length,
                ["items"] = Json(items)
            }
        };
    }

    private static string NodeId(JsonObject parameters)
    {
        var id = String(parameters, "id");
        if (string.IsNullOrWhiteSpace(id) || id.Length > 32)
            throw new BridgeException("INVALID_ARGUMENT", "缺少 id");
        return id;
    }

    private static JsonObject EditorNode(JsonObject parameters, string home)
    {
        Keys(parameters, "id", "source");
        string id = NodeId(parameters);
        var sources = LoadEditorSources(home);
        var node = NodeCatalog.Parse(sources.NodeJson).Find(id) ?? throw new BridgeException("NOT_FOUND", "节点不存在");
        return new()
        {
            ["status"] = "ok",
            ["data"] = new JsonObject
            {
                ["version"] = sources.EditorVersion,
                ["sourceSha256"] = sources.SourceSha256,
                ["node"] = Json(node)
            }
        };
    }

    internal static JsonObject Invoke(string method, JsonObject p, string home)
    {
        if (method == "visual.bindings")
        {
            Keys(p, "type", "query", "offset", "limit", "verify");
            string? type = String(p, "type"), query = String(p, "query");
            if (type is not (null or "icon" or "effect" or "object" or "image" or "ui_effect") || query?.Length > 128)
                throw new BridgeException("INVALID_ARGUMENT", "视觉查询参数无效");
            int offset = Integer(p, "offset", 0, 0, int.MaxValue), limit = Integer(p, "limit", 20, 1, 100);
            bool verify = Boolean(p, "verify");
            string index = Path.Combine(home, "visual-bindings.json");
            if (!File.Exists(index)) throw new BridgeException("VISUAL_INDEX_MISSING", "视觉绑定索引不存在，请先构建索引。");
            string current = Path.Combine(home, "data", "current");
            DataPack? visualPack;
            try { visualPack = Directory.Exists(current) || File.Exists(current) ? DataPack.LoadSupported(current) : null; }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or JsonException)
            { throw new BridgeException("INVALID_DATA_PACK", "当前数据包无效。"); }
            try
            {
                var visualResult = VisualBindings.Query(index, visualPack, type, query, offset, limit);
                var data = Json(visualResult)!.AsObject();
                data["previews"] = Json(VisualPreviews.Inspect(AssetSources.Read(home).Roots,
                    visualResult.Items.Select(i => new VisualPreviewInput(i.Type, i.Id, i.ResourceId, i.Reference)), verify));
                return new JsonObject { ["status"] = "ok", ["data"] = data };
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or JsonException)
            { throw new BridgeException("INVALID_VISUAL_INDEX", "视觉绑定索引无效。"); }
        }
        if (method == "audio.bindings")
        {
            Keys(p, "type", "status", "query", "offset", "limit");
            string? type = String(p, "type"), status = String(p, "status"), query = String(p, "query");
            if (type is not (null or "sfx" or "music") || status is not (null or "bound" or "ambiguous" or "unresolved") || query?.Length > 128)
                throw new BridgeException("INVALID_ARGUMENT", "音频查询参数无效");
            int offset = Integer(p, "offset", 0, 0, int.MaxValue), limit = Integer(p, "limit", 20, 1, 100);
            string index = Path.Combine(home, "audio-bindings.json");
            if (!File.Exists(index)) throw new BridgeException("AUDIO_INDEX_MISSING", "音频绑定索引不存在，请先构建索引。");
            string current = Path.Combine(home, "data", "current");
            DataPack? audioPack;
            try { audioPack = Directory.Exists(current) || File.Exists(current) ? DataPack.LoadSupported(current) : null; }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or JsonException)
            { throw new BridgeException("INVALID_DATA_PACK", "当前数据包无效。"); }
            try { return new JsonObject { ["status"] = "ok", ["data"] = Json(AudioBindings.Query(index, audioPack, type, status, query, offset, limit)) }; }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or JsonException)
            { throw new BridgeException("INVALID_AUDIO_INDEX", "音频绑定索引无效。"); }
        }
        if (method == "data.check_version")
        {
            Keys(p);
            try
            {
                return new JsonObject { ["status"] = "ok", ["data"] = Json(EditorSources.CheckVersion(ReadGameRoot(home))) };
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or BridgeException)
            {
                var unavailable = EditorSources.CheckVersion(null) with { Status = "unavailable", Reason = "无法读取游戏目录配置" };
                return new JsonObject { ["status"] = "ok", ["data"] = Json(unavailable) };
            }
        }
        if (method == "data.sources")
            return InspectSources(p, home);
        if (method == "sources.search")
            return SearchSources(p, home);
        if (method == "node.definition" && String(p, "source") == "editor")
            return EditorNode(p, home);
        var pack = DataPack.LoadSupported(Path.Combine(home, "data", "current"));
        JsonObject result = new()
        {
            ["version"] = pack.Version,
            ["packSha256"] = pack.PackSha256
        };
        if (method == "data.status")
        {
            Keys(p);
            result["schemaVersion"] = 1;
            result["counts"] = Json(pack.Records.GroupBy(x => x.Type).OrderBy(x => x.Key).Select(x => new { type = x.Key, count = x.Count() }));
        }
        else if (method == "node.definition")
        {
            Keys(p, "id", "source");
            if (String(p, "source") is not (null or "pack"))
                throw new BridgeException("INVALID_ARGUMENT", "数据来源无效");
            var id = NodeId(p);
            var node = NodeCatalog.Parse(pack.Files["node_defs.json"]).Find(id) ?? throw new BridgeException("NOT_FOUND", "节点不存在");
            result["node"] = Json(node);
        }
        else if (method == "data.compare")
        {
            Keys(p, "baselinePath");
            string path = String(p, "baselinePath") ?? throw new BridgeException("INVALID_ARGUMENT", "缺少 baselinePath");
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
                throw new BridgeException("PATH_DENIED", "需要本机绝对路径");
            path = Path.GetFullPath(path);
            string root = Path.GetPathRoot(path)!;
            if (new DriveInfo(root).DriveType is DriveType.Network or DriveType.NoRootDirectory)
                throw new BridgeException("PATH_DENIED", "不支持网络路径");
            string current = root;
            foreach (string part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new BridgeException("PATH_DENIED", "路径不能经过链接");
            }
            foreach (string file in DataPack.RequiredFiles.Append("manifest.json"))
                FileIdentity.RequireSingleLink(Path.Combine(path, file));
            var before = DataPack.Load(path);
            var diff = DataDiff.Compare(before, pack);
            var types = before.Records.Select(x => x.Type).Union(pack.Records.Select(x => x.Type)).Order(StringComparer.Ordinal);
            result["from"] = diff.From;
            result["to"] = diff.To;
            result["counts"] = Json(types.Select(t => new { type = t, added = diff.Added.Count(x => x.Type == t), removed = diff.Removed.Count(x => x.Type == t), changed = diff.Changed.Count(x => x.Before.Type == t) }));
            var n = diff.NodeChanges;
            var confirmed = n.Changes.Where(c => c.Kind == "changed" && c.Categories.Any(x => x is "name" or "graphFamily" or "pinAdded" or "pinRemoved" or "pinType"))
                .Take(100).Select(c => new { c.Id, beforeName = c.Before?.Name, afterName = c.After?.Name, categories = c.Categories.Where(x => x is "name" or "graphFamily" or "pinAdded" or "pinRemoved" or "pinType") });
            result["countsMeaning"] = "changed 表示原始记录差异，不代表行为变化；节点显示名等已确认差异见 nodeSummary.confirmed。";
            result["nodeSummary"] = Json(new
            {
                n.Added,
                n.Removed,
                n.Changed,
                n.ComparableChanges,
                n.MetadataOnlyChanges,
                n.IncompleteComparisons,
                n.CoverageOnlyChanges,
                n.TruncatedPins,
                confirmed
            });
        }
        else if (method is "assets.audit" or "assets.search")
        {
            var (roots, configWarnings) = AssetSources.Read(home);
            if (method == "assets.search")
            {
                Keys(p, "type", "query", "limit");
                var type = String(p, "type");
                var query = String(p, "query");
                if (type?.Length > 128 || query?.Length > 32768)
                    throw new BridgeException("INVALID_ARGUMENT", "查询参数过长");
                var results = new AssetSearch(pack).SearchCatalog(type, query, Integer(p, "limit", 50, 1, 1000), roots);
                result["items"] = Json(results.Items);
                result["warnings"] = Json(configWarnings.Select(x => new AssetSearchWarning("config", x)).Concat(results.Warnings));
            }
            else
            {
                Keys(p, "type", "status", "offset", "limit", "verify");
                var type = String(p, "type");
                var status = String(p, "status");
                if (type is not (null or "sfx" or "music" or "image" or "ui_effect") || status is not (null or "matched" or "missingLocal" or "localOnly" or "nameChanged"))
                    throw new BridgeException("INVALID_ARGUMENT", "类型或状态无效");
                int offset = Integer(p, "offset", 0, 0, int.MaxValue), limit = Integer(p, "limit", 50, 1, 100);
                var audit = AssetCoverage.Audit(pack, roots, Boolean(p, "verify"));
                var filtered = audit.Items.Where(x => (type is null || x.Type == type) && (status is null || x.Status == status)).ToArray();
                result["summary"] = Json(audit.Summary);
                result["total"] = filtered.Length;
                result["items"] = Json(filtered.Skip(offset).Take(limit));
                result["warnings"] = Json(configWarnings.Select(x => new AssetSearchWarning("config", x)).Concat(audit.Warnings));
            }
        }
        return new()
        {
            ["status"] = "ok",
            ["data"] = result
        };
    }
}
