using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Miliastra.Data;

namespace Miliastra.Assets;

public sealed record VisualBindingItem(string Type, string Id, string? Name = null, string? NameSource = null, string? Category = null, string? ResourceId = null, string? Reference = null, string? AssetName = null, string[]? Tags = null, string? ModelId = null, string? IconSource = null, string? IconSourceId = null, string? EntityName = null, string? OutfitName = null, string? GroupId = null, string? IconPathHash = null, double? DurationSeconds = null, string? EffectType = null, string? Kind = null, string? IconType = null, string? ResourceKey = null, string? AssetPath = null, string? Guid = null, int? Width = null, int? Height = null);
public sealed record VisualBindingSummary(string Type, int Total, int Named, int IconPaths, int ResourceIds);
public sealed record VisualBindingBuildResult(string Version, string SourceSha256, string IndexSha256, string ConfigCommit, IReadOnlyList<VisualBindingSummary> Summary);
public sealed record VisualBindingQueryResult(string Version, string SourceSha256, string IndexSha256, string ConfigCommit, IReadOnlyList<VisualBindingSummary> Summary, int Total, int Offset, IReadOnlyList<VisualBindingItem> Items);
internal sealed record VisualBindingSnapshot(string Version, string SourceSha256, string ConfigCommit, IReadOnlyList<VisualBindingItem> Items);

public static class VisualBindings
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private const int MaxIndex = 32 * 1024 * 1024;
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Local(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//"))
            throw new InvalidDataException("Local absolute path required");
        var full = Path.GetFullPath(path);
        if (new DriveInfo(Path.GetPathRoot(full)!).DriveType is DriveType.Network or DriveType.NoRootDirectory)
            throw new InvalidDataException("Local drive required");
        return full;
    }
    private static void Check(string path)
    {
        var root = Path.GetPathRoot(path)!;
        var current = root;
        foreach (var part in path[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked path forbidden");
        }
    }
    private static bool Inside(string path, string root)
    {
        var p = Path.GetRelativePath(root, path);
        return p == "." || (!Path.IsPathRooted(p) && p != ".." && !p.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }
    private static byte[] Read(string path, int max)
    {
        Check(path);
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (f.Length > max)
            throw new InvalidDataException("Input too large");
        byte[] b = new byte[checked((int)f.Length)];
        f.ReadExactly(b);
        if (f.ReadByte() != -1)
            throw new InvalidDataException("Input changed");
        return b;
    }
    private static string? V(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;
    private static string Required(JsonElement e, string k) => V(e, k) ?? throw new InvalidDataException("Missing " + k);
    private static string[] Array(JsonElement e, string key) => e.TryGetProperty(key, out var a) ? a.EnumerateArray().Select(x => x.ToString()).ToArray() : [];
    private static double? Number(JsonElement e, string key) => e.TryGetProperty(key, out var a) ? a.GetDouble() : null;
    private static string? Nonempty(string? s) => string.IsNullOrEmpty(s) ? null : s;
    private static VisualBindingSummary[] Summarize(IEnumerable<VisualBindingItem> a) => a.GroupBy(x => x.Type).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new VisualBindingSummary(g.Key, g.Count(), g.Count(x => !string.IsNullOrEmpty(x.Name)), g.Count(x => !string.IsNullOrEmpty(x.Reference)), g.Count(x => !string.IsNullOrEmpty(x.ResourceId)))).ToArray();
    public static VisualBindingBuildResult Build(string gameRoot, string configRoot, string outputFile)
    {
        string root = Local(gameRoot), config = Local(configRoot), output = Local(outputFile);
        Check(root);
        Check(config);
        string parent = Path.GetDirectoryName(output) ?? throw new InvalidDataException("Output parent required");
        Check(parent);
        if (Inside(output, root) || Inside(output, config) || File.Exists(output) || Directory.Exists(output))
            throw new InvalidDataException("Unsafe output");
        var editor = EditorSources.Load(root);
        var tables = new Dictionary<string, JsonDocument>(StringComparer.Ordinal);
        try
        {
            foreach (var (relative, expected) in SupportedProfile.VisualTableSha256.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var path = Path.Combine(config, relative.Replace('/', Path.DirectorySeparatorChar));
                var data = Read(path, 64 * 1024 * 1024);
                if (Hash(data) != expected)
                    throw new InvalidDataException("Configuration fingerprint mismatch: " + relative);
                tables.Add(relative, JsonDocument.Parse(data));
            }
            JsonElement Rows(string n) => tables["ExcelBinOutput/" + n + "ExcelConfigData.json"].RootElement;
            var needed = new HashSet<string>(StringComparer.Ordinal);
            string[] textFields = ["nameTextMapHash", "LEMCMECBMGO", "JEDPNIDICDG", "GKCMEECKFFN", "DFDAKHGEHHM", "JLFOLBFFFHM", "PGGPCBGFBCG"];
            foreach (var pair in tables.Where(x => x.Key.StartsWith("ExcelBinOutput/", StringComparison.Ordinal)))
                foreach (var row in pair.Value.RootElement.EnumerateArray())
                    foreach (var field in textFields)
                    {
                        var key = V(row, field);
                        if (key is not null)
                            needed.Add(key);
                    }
            var texts = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var path in new[] { "TextMap/TextMapCHS.json", "TextMap/TextMap_MediumCHS.json" })
                foreach (var entry in tables[path].RootElement.EnumerateObject())
                    if (needed.Contains(entry.Name))
                        texts.TryAdd(entry.Name, Nonempty(entry.Value.GetString()));
            string? Text(string? hash) => hash is not null && texts.TryGetValue(hash, out var text) ? text : null;
            string? Label(JsonElement e, string key) => Text(V(e, key));
            Dictionary<string, JsonElement> Keyed(string n, string key) => Rows(n).EnumerateArray().ToDictionary(e => Required(e, key), e => e, StringComparer.Ordinal);
            var items = new List<VisualBindingItem>();
            var imageAssets = tables["BinOutput/Beyond/10239658231003490456.json"].RootElement.EnumerateArray()
                .ToDictionary(x => Required(x, "IOMIJFIHFGD"), x => x, StringComparer.Ordinal);
            var uiAssets = tables["BinOutput/Beyond/15629267163357694612.json"].RootElement.EnumerateArray()
                .ToDictionary(x => Required(x, "IOMIJFIHFGD"), x => x, StringComparer.Ordinal);
            JsonElement Asset(Dictionary<string, JsonElement> assets, string? id, string extension)
            {
                if (id is null || !assets.TryGetValue(id, out var asset) ||
                    !Required(asset, "KINGENHHOEG").EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Missing or invalid visual resource: " + id);
                return asset;
            }
            var imageTypes = Keyed("BeyondCustomUIImageType", "id");
            var imageTags = Keyed("BeyondCustomUIImageTag", "id");
            var effectTags = Keyed("BeyondEffectTag", "id");
            var iconTypes = Keyed("BeyondIconCategory", "id");
            var uiTypes = Keyed("BeyondUIEffectCategory", "id");
            var uiTags = Keyed("BeyondUIEffectTag", "id");
            string[] Labels(string[] ids, Dictionary<string, JsonElement> dict, string field) => ids.Select(i => dict.TryGetValue(i, out var e) ? Label(e, field) ?? i : i).ToArray();
            foreach (var r in Rows("BeyondCustomUIImageIcon").EnumerateArray())
            {
                var resourceId = V(r, "LGDDFAJLNOA");
                var asset = Asset(imageAssets, resourceId, ".png");
                var path = Required(asset, "KINGENHHOEG");
                var dimensions = asset.GetProperty("JBKEFLIHGBL");
                var assetName = Path.GetFileNameWithoutExtension(path);
                items.Add(new("image", Required(r, "id"), Name: assetName, NameSource: "resourcePath",
                    Category: string.Join(", ", Labels(Array(r, "LICNCIFFGAH"), imageTypes, "nameTextMapHash")),
                    ResourceId: resourceId, AssetName: assetName,
                    Tags: Labels(Array(r, "tags"), imageTags, "nameTextMapHash"),
                    ResourceKey: Required(asset, "INBMJMDFOKK"), AssetPath: path, Guid: Required(asset, "guid"),
                    Width: dimensions.GetProperty("width").GetInt32(), Height: dimensions.GetProperty("height").GetInt32()));
            }
            foreach (var r in Rows("BeyondUIEffect").EnumerateArray())
            {
                var cat = V(r, "KAAMGDEOIEK");
                var resourceId = V(r, "MCPPEDLCBCN");
                var asset = Asset(uiAssets, resourceId, ".prefab");
                if (V(asset, "IAGFEBMAHMB") != "EffectPrefab")
                    throw new InvalidDataException("UI resource is not an effect prefab: " + resourceId);
                var path = Required(asset, "KINGENHHOEG");
                items.Add(new("ui_effect", Required(r, "id"),
                    Name: Label(r, "GKCMEECKFFN"), NameSource: "BeyondUIEffect.GKCMEECKFFN",
                    Category: cat is not null && uiTypes.TryGetValue(cat, out var c) ? Label(c, "DFDAKHGEHHM") : null,
                    ResourceId: resourceId, AssetName: Path.GetFileNameWithoutExtension(path),
                    Tags: Labels(Array(r, "tagList"), uiTags, "JLFOLBFFFHM"),
                    IconPathHash: V(r, "iconPathHash"), DurationSeconds: Number(r, "duration"),
                    EffectType: V(r, "effectType"), ResourceKey: Required(asset, "INBMJMDFOKK"),
                    AssetPath: path, Guid: Required(asset, "guid")));
            }
            foreach (var r in Rows("BeyondIcon").EnumerateArray())
            {
                var name = Label(r, "JEDPNIDICDG");
                items.Add(new("icon", Required(r, "HJFNNCNJOMD"),
                    Name: name, NameSource: name is null ? null : "BeyondIcon.JEDPNIDICDG",
                    Category: V(r, "KAAMGDEOIEK") is string category && iconTypes.TryGetValue(category, out var iconCategory)
                        ? Label(iconCategory, "nameTextMapHash") : null,
                    Reference: Nonempty((V(r, "OADANNPHEFJ") ?? "") + (V(r, "MGFKHGIIJKE") ?? "")),
                    IconType: V(r, "iconType")));
            }
            foreach (var r in Rows("BeyondEffect").EnumerateArray())
            {
                var name = Label(r, "LEMCMECBMGO");
                items.Add(new("effect", Required(r, "id"),
                    Name: name, NameSource: name is null ? null : "BeyondEffect.LEMCMECBMGO", Reference: V(r, "HEHBNDJCHHN"),
                    AssetName: V(r, "effectName"), Tags: Labels(Array(r, "tagList"), effectTags, "JLFOLBFFFHM"),
                    IconPathHash: V(r, "iconPathHash"), DurationSeconds: Number(r, "duration")));
            }
            var entities = Keyed("BeyondOfficialEntity", "id");
            var appearances = Keyed("BeyondNpcPrefabAppearance", "DLGDNENOGCG");
            var gadgets = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var r in Rows("BeyondGadgetList").EnumerateArray())
            {
                var id = V(r, "CNEBMBBHEHL");
                if (V(r, "MGLANOPDGAI") != "OFFICIAL" || id is null)
                    continue;
                if (gadgets.TryGetValue(id, out var old) && (V(old, "icon") != V(r, "icon") || Label(old, "nameTextMapHash") != Label(r, "nameTextMapHash")))
                    throw new InvalidDataException("Conflicting gadget alias");
                gadgets[id] = r;
            }
            // NPC variants inherit their icon from the unique primary appearance.
            var groups = appearances.GroupBy(x => Required(x.Value, "CFIHPGIEOBE"))
                .ToDictionary(g => g.Key, g =>
                {
                    var matches = g.Where(x => gadgets.ContainsKey(x.Key)).ToArray();
                    if (matches.Length != 1 || V(matches[0].Value, "sortOrder") != "1")
                        throw new InvalidDataException("Invalid appearance group");
                    return matches[0].Key;
                });
            if (entities.Count != editor.Prefabs.Count || appearances.Keys.Any(k => !entities.ContainsKey(k)))
                throw new InvalidDataException("Prefab IDs differ");
            var kinds = new Dictionary<string, int> { ["Gadget"] = 1402, ["Monster"] = 1405, ["Avatar"] = 1404, ["Player"] = 1403, ["Level"] = 1401 };
            foreach (var (id, e) in entities)
            {
                if (!long.TryParse(id, out var n) || !editor.Prefabs.TryGetValue(n, out var prefab))
                    throw new InvalidDataException("Prefab missing");
                var kind = Required(e, "entityType");
                if (!kinds.TryGetValue(kind, out int expected) || expected != prefab.Kind)
                    throw new InvalidDataException("Prefab kind differs");
                string? model = V(e, "OGNGONIHOIP");
                if (expected is 1402 or 1405 && (model is null || prefab.ModelId?.ToString() != model))
                    throw new InvalidDataException("Prefab model differs");
                string? en = Label(e, "nameTextMapHash"), outfit = null, group = null;
                if (appearances.TryGetValue(id, out var app))
                {
                    outfit = Label(app, "PGGPCBGFBCG");
                    group = Required(app, "CFIHPGIEOBE");
                }
                string iconId = group is null ? id : groups[group];
                string? icon = null;
                if (gadgets.TryGetValue(iconId, out var ig))
                    icon = V(ig, "icon");
                if (icon?.EndsWith('/') == true)
                    icon = null;
                string? gn = gadgets.TryGetValue(id, out var g) ? Label(g, "nameTextMapHash") : null;
                string? name = gn ?? outfit ?? en;
                if (name is null || (group is not null && (outfit is null || icon is null)))
                    throw new InvalidDataException("Missing object evidence");
                items.Add(new("object", id, Name: name,
                    NameSource: gn is not null ? "BeyondGadgetList" : outfit is not null ? "BeyondNpcPrefabAppearance" : "BeyondOfficialEntity",
                    Reference: icon, ModelId: model, IconSource: icon is null ? "absent" : id == iconId ? "direct" : "group",
                    IconSourceId: icon is null ? null : iconId, EntityName: en, OutfitName: outfit, GroupId: group, Kind: kind));
            }
            items = items.OrderBy(x => x.Type, StringComparer.Ordinal).ThenBy(x => x.Id, StringComparer.Ordinal).ToList();
            var snapshot = new VisualBindingSnapshot(SupportedProfile.Version, editor.SourceSha256, SupportedProfile.VisualConfigCommit, items);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, Json);
            if (bytes.Length > MaxIndex)
                throw new InvalidDataException("Index too large");
            var hash = Hash(bytes);
            if (hash != SupportedProfile.VisualIndexSha256)
                throw new InvalidDataException("Generated visual index fingerprint is unsupported: " + hash);
            Check(parent);
            using (var f = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                f.Write(bytes);
            return new(snapshot.Version, snapshot.SourceSha256, hash, snapshot.ConfigCommit, Summarize(items));
        }
        finally { foreach (var doc in tables.Values) doc.Dispose(); }
    }
    public static VisualBindingQueryResult Query(string indexFile, DataPack? pack, string? type = null, string? query = null, int offset = 0, int limit = 20)
    {
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        if (query is { Length: > 128 }) throw new ArgumentException("Query too long", nameof(query));
        if (type is not null && type is not ("image" or "ui_effect" or "icon" or "effect" or "object"))
            throw new ArgumentException("Invalid visual type", nameof(type));
        if (pack is not null && !SupportedProfile.Supports(pack.Version, pack.PackSha256))
            throw new InvalidDataException("Unsupported data pack");
        byte[] data = Read(Local(indexFile), MaxIndex);
        var hash = Hash(data);
        if (hash != SupportedProfile.VisualIndexSha256)
            throw new InvalidDataException("Unsupported or modified visual index");
        var snapshot = JsonSerializer.Deserialize<VisualBindingSnapshot>(data, Json) ?? throw new InvalidDataException("Invalid index");
        if (snapshot.Version != SupportedProfile.Version || snapshot.SourceSha256 != SupportedProfile.EditorSourceSha256 || snapshot.ConfigCommit != SupportedProfile.VisualConfigCommit || snapshot.Items is null)
            throw new InvalidDataException("Invalid index version");
        if (pack is not null)
            VerifyPack(pack, snapshot.Items);
        query = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        bool Match(string? value) => query is null || value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
        bool Includes(VisualBindingItem x) => query is null ||
            Match(x.Id) || Match(x.Name) || Match(x.ResourceId) || Match(x.Reference) ||
            Match(x.AssetName) || Match(x.Category) || Match(x.ModelId) || Match(x.EntityName) ||
            Match(x.OutfitName) || Match(x.IconType) || Match(x.IconPathHash) || Match(x.ResourceKey) ||
            Match(x.AssetPath) || Match(x.Guid) || (x.Tags?.Any(Match) ?? false);
        int Rank(VisualBindingItem x)
        {
            if (query is null) return 2;
            if (string.Equals(x.Id, query, StringComparison.OrdinalIgnoreCase)) return 0;
            return new[] { x.ResourceId, x.ModelId, x.IconPathHash, x.ResourceKey, x.Guid }
                .Any(value => string.Equals(value, query, StringComparison.OrdinalIgnoreCase)) ? 1 : 2;
        }
        var filtered = snapshot.Items.Where(x => (type is null || x.Type == type) && Includes(x))
            .OrderBy(Rank).ThenBy(x => x.Type, StringComparer.Ordinal)
            .ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();
        return new(snapshot.Version, snapshot.SourceSha256, hash, snapshot.ConfigCommit, Summarize(snapshot.Items), filtered.Length, offset, filtered.Skip(offset).Take(limit).ToArray());
    }
    private static void VerifyPack(DataPack pack, IReadOnlyList<VisualBindingItem> items)
    {
        // The pack carries these three tables; UI resources have no corresponding pack entries.
        var expected = items.Where(x => x.Type is "object" or "effect" or "icon")
            .ToDictionary(x => (x.Type, x.Id));
        var records = pack.Records.Where(x => x.Type is "object" or "effect" or "icon").ToArray();
        if (records.Length != expected.Count)
            throw new InvalidDataException("Visual pack record count differs");
        var seen = new HashSet<(string, string)>();
        foreach (var record in records)
        {
            var key = (record.Type, record.Id);
            if (!seen.Add(key) || !expected.TryGetValue(key, out var item) ||
                Nonempty(record.Reference) != Nonempty(item.Reference) ||
                (record.Type != "icon" && Nonempty(record.Name) != Nonempty(item.Name)))
                throw new InvalidDataException("Visual pack record differs: " + record.Type + "/" + record.Id);
        }
    }

}
