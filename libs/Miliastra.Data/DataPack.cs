using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Miliastra.Data;

public sealed record ResourceRecord(string Type, string Id, string? Name = null, string? Category = null,
    double? DurationSeconds = null, string? Reference = null, string[]? OriginalTags = null, string[]? ExtendedTags = null);
public sealed record PackManifest(int SchemaVersion, string Version, Dictionary<string, string> Files, string PackSha256);

public sealed class DataPack
{
    public static readonly string[] RequiredFiles = ["BaseCatalog.pb", "EntityCatalog.tsv", "OfficialObjects.pb", "node_defs.json"];
    public static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    public string Version
    {
        get;
    }
    public string PackSha256
    {
        get;
    }
    public IReadOnlyDictionary<string, byte[]> Files
    {
        get;
    }
    public IReadOnlyList<ResourceRecord> Records
    {
        get;
    }

    private DataPack(PackManifest manifest, Dictionary<string, byte[]> files)
    {
        Version = manifest.Version;
        PackSha256 = manifest.PackSha256;
        Files = files;
        Records = Index.Read(files);
    }

    public IReadOnlyList<ResourceRecord> Search(string? type = null, string? query = null, int limit = 50)
    {
        if (limit is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(limit));
        return Records.Where(r =>
            (string.IsNullOrWhiteSpace(type) || string.Equals(r.Type, type, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(query) || r.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             (r.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))).Take(limit).ToArray();
    }

    public static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    public static string PackHash(string version, IReadOnlyDictionary<string, string> files) =>
        Hash(Encoding.UTF8.GetBytes("miliastra-data-v1\n" + version + "\n" +
            string.Concat(files.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}\t{x.Value}\n"))));

    // A content hash alone cannot establish a version. Host writes require a separately verified profile.
    public static DataPack LoadSupported(string directory)
    {
        var pack = Load(directory);
        if (!SupportedProfile.Supports(pack.Version, pack.PackSha256))
            throw new InvalidDataException("Unsupported data profile or fingerprint");
        return pack;
    }

    public static DataPack Load(string directory)
    {
        var root = Path.GetFullPath(directory);
        RejectLink(root);
        var manifestPath = Path.Combine(root, "manifest.json");
        RejectLink(manifestPath);
        var manifest = JsonSerializer.Deserialize<PackManifest>(File.ReadAllBytes(manifestPath), JsonOptions)
            ?? throw new InvalidDataException("Missing manifest");
        if (manifest.SchemaVersion != 1 || string.IsNullOrWhiteSpace(manifest.Version) ||
            manifest.Version.Contains('\n') || manifest.Version.Contains('\r') || manifest.Files is null ||
            manifest.Files.Count != RequiredFiles.Length || RequiredFiles.Any(x => !manifest.Files.ContainsKey(x)))
            throw new InvalidDataException("Invalid manifest or required files");
        var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var name in RequiredFiles)
        {
            var path = Path.Combine(root, name);
            RejectLink(path);
            var data = File.ReadAllBytes(path);
            if (!string.Equals(Hash(data), manifest.Files[name], StringComparison.Ordinal))
                throw new InvalidDataException($"Hash mismatch: {name}");
            bytes.Add(name, data);
        }
        if (!string.Equals(PackHash(manifest.Version, manifest.Files), manifest.PackSha256, StringComparison.Ordinal))
            throw new InvalidDataException("Pack hash mismatch");
        return new(manifest, bytes);
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked pack file is not allowed");
    }
}

internal readonly record struct Field(int Number, int Wire, ulong Value, byte[]? Bytes);
internal static class Proto
{
    public static List<Field> Read(byte[] bytes) => global::Proto.WireFields(bytes)
        .Select(f => new Field(f.Number, f.Type, f.Value, f.Bytes)).ToList();
    public static IEnumerable<byte[]> Bodies(List<Field> fields, int n) => fields.Where(x => x.Number == n && x.Wire == 2).Select(x => x.Bytes!);
    public static ulong Number(List<Field> fields, int n) => fields.FirstOrDefault(x => x.Number == n && x.Wire == 0).Value;
    public static string? Text(List<Field> fields, int n)
    {
        var bytes = fields.FirstOrDefault(x => x.Number == n && x.Wire == 2).Bytes;
        return bytes == null ? null : new UTF8Encoding(false, true).GetString(bytes);
    }
}

internal static class Index
{
    public static IReadOnlyList<ResourceRecord> Read(Dictionary<string, byte[]> files)
    {
        var result = new List<ResourceRecord>();
        var baseFields = Proto.Read(files["BaseCatalog.pb"]);
        foreach (var body in Proto.Bodies(baseFields, 2))
        {
            var item = Proto.Read(body);
            var ms = Proto.Number(item, 4);
            result.Add(new("effect", Proto.Number(item, 2).ToString(), Proto.Text(item, 1),
                DurationSeconds: ms is 0 or ulong.MaxValue ? null : ms / 1000.0, Reference: Proto.Text(item, 5)));
        }
        foreach (var container in Proto.Bodies(baseFields, 4))
        {
            var audio = Proto.Read(container);
            foreach (var (field, type) in new[] { (1, "sfx"), (2, "sfx_category"), (3, "music"), (4, "music_category") })
                foreach (var body in Proto.Bodies(audio, field))
                {
                    var item = Proto.Read(body);
                    var duration = item.FirstOrDefault(x => x.Number == 3 && x.Wire == 5).Bytes;
                    var category = Proto.Number(item, 4);
                    result.Add(new(type, Proto.Number(item, 1).ToString(), Proto.Text(item, 2),
                        DurationSeconds: duration is null ? null : BitConverter.ToSingle(duration),
                        Category: category == 0 ? null : category.ToString()));
                }
        }
        foreach (var body in Proto.Bodies(baseFields, 10))
        {
            var item = Proto.Read(body);
            result.Add(new("icon", Proto.Number(item, 1).ToString(), Reference: Proto.Text(item, 2)));
        }
        var entities = new Dictionary<string, (string Kind, string Model, string Icon)>();
        foreach (var line in Encoding.UTF8.GetString(files["EntityCatalog.tsv"]).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var columns = line.TrimEnd('\r').Split('\t');
            if (columns.Length < 4 || !ulong.TryParse(columns[0], out _) || !uint.TryParse(columns[1], out _) ||
                !uint.TryParse(columns[2], out _) || !entities.TryAdd(columns[0], (columns[1], columns[2], columns[3])))
                throw new InvalidDataException("Invalid entity table");
        }
        foreach (var body in Proto.Bodies(Proto.Read(files["OfficialObjects.pb"]), 1))
        {
            var item = Proto.Read(body);
            var raw = Proto.Bodies(item, 1).FirstOrDefault() ?? throw new InvalidDataException("Missing object body");
            string id = Proto.Number(Proto.Read(raw), 1).ToString();
            entities.TryGetValue(id, out var entity);
            result.Add(new("object", id, Proto.Text(item, 2), entity.Kind, Reference: Proto.Text(item, 3) ?? entity.Icon));
        }
        using var nodes = JsonDocument.Parse(files["node_defs.json"]);
        if (nodes.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid node definitions");
        foreach (var item in nodes.RootElement.EnumerateObject())
        {
            var value = item.Value;
            var name = value.TryGetProperty("text", out var text) ? text.EnumerateArray().Where(t => t[0].GetInt32() == 206).Select(t => t[2].GetString()).FirstOrDefault() : null;
            result.Add(new("node_definition", item.Name, name));
        }
        var duplicate = result.GroupBy(x => (x.Type, x.Id)).FirstOrDefault(x => x.Count() > 1);
        if (duplicate != null)
            throw new InvalidDataException($"Duplicate resource: {duplicate.Key}");
        return result;
    }
}
