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
    internal static JsonObject Invoke(string method, JsonObject p, string home)
    {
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
            Keys(p, "id");
            var id = String(p, "id");
            if (string.IsNullOrWhiteSpace(id) || id.Length > 32)
                throw new BridgeException("INVALID_ARGUMENT", "缺少 id");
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
