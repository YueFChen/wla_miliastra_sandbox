using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Miliastra.Data;

public sealed record BindingField(string Name, string Source);
public sealed record BindingInspection(string GameVersion, string EditorVersion, string SourceSha256, int InputFiles,
    int Nodes, int NativeKeys, int Prefabs, int Models, string? BaselineSha256, bool? NodeDataMatches,
    bool? PrefabBodiesMatch, bool? ModelDataMatches, BindingField[] Fields);

public sealed record BindingResult(string Version, string PackSha256, string SourceSha256);

public static class EditorBinding
{
    private static readonly BindingField[] Fields = [new("node_definitions", "editor"), new("prefab_bodies", "editor"),
        new("object_types", "editor"), new("model_ids", "editor"), new("model_defaults", "supplement"),
        new("object_names", "supplement"), new("object_icons", "supplement"), new("base_catalog", "supplement")];
    public static DataPack LoadSupplement(string path)
    {
        path = LocalPath(path);
        CheckAncestors(path);
        return DataPack.LoadSupported(path);
    }
    public static BindingInspection Inspect(EditorSources sources, DataPack? baseline)
    {
        var nodes = NodeCatalog.Parse(sources.NodeJson);
        bool? nodeMatch = null, bodyMatch = null, modelMatch = null;
        if (baseline != null)
        {
            using var a = JsonDocument.Parse(sources.NodeJson);
            using var b = JsonDocument.Parse(baseline.Files["node_defs.json"]);
            nodeMatch = JsonElement.DeepEquals(a.RootElement, b.RootElement);
            var objects = Objects(baseline);
            bodyMatch = objects.Count == sources.Prefabs.Count && sources.Prefabs.All(p => objects.TryGetValue(p.Key, out var item) && p.Value.Body.SequenceEqual(item.Body));
            var rows = Rows(baseline);
            modelMatch = rows.Count == sources.Prefabs.Count && sources.Prefabs.All(p => rows.TryGetValue(p.Key, out var row) && row.Kind == p.Value.Kind && (!p.Value.ModelId.HasValue || row.Model == p.Value.ModelId));
        }
        return new(sources.GameVersion, sources.EditorVersion, sources.SourceSha256, sources.InputFiles, nodes.Nodes.Count,
            nodes.Nodes.Sum(n => n.NativeKeys?.Count ?? 0), sources.Prefabs.Count, sources.Prefabs.Values.Count(p => p.ModelId.HasValue),
            baseline?.PackSha256, nodeMatch, bodyMatch, modelMatch, Fields);
    }
    private sealed record ObjectEntry(byte[] Body, string Name, string? Icon);
    private sealed record Row(int Kind, long Model, string Icon);
    private static Dictionary<long, ObjectEntry> Objects(DataPack pack) => Proto.Bodies(Proto.Read(pack.Files["OfficialObjects.pb"]), 1).Select(body =>
    {
        var f = Proto.Read(body);
        var raw = Proto.Bodies(f, 1).Single();
        return (Id: checked((long)Proto.Number(Proto.Read(raw), 1)), Item: new ObjectEntry(raw, Proto.Text(f, 2) ?? "", Proto.Text(f, 3)));
    }).ToDictionary(x => x.Id, x => x.Item);
    private static Dictionary<long, Row> Rows(DataPack pack) => Encoding.UTF8.GetString(pack.Files["EntityCatalog.tsv"]).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
    {
        var c = line.TrimEnd('\r').Split('\t');
        return (Id: long.Parse(c[0], CultureInfo.InvariantCulture), Item: new Row(int.Parse(c[1], CultureInfo.InvariantCulture), long.Parse(c[2], CultureInfo.InvariantCulture), c[3]));
    }).ToDictionary(x => x.Id, x => x.Item);
    public static BindingResult Bind(EditorSources sources, DataPack supplement, string gameRoot, string supplementRoot, string destination)
    {
        ValidateSources(sources, supplement);
        destination = ValidatePaths(gameRoot, supplementRoot, destination);
        var (content, manifest) = BuildPack(sources, supplement);
        WritePack(destination, content, manifest, sources, supplement);
        return new(manifest.Version, manifest.PackSha256, sources.SourceSha256);
    }

    private static void ValidateSources(EditorSources sources, DataPack supplement)
    {
        if (!SupportedProfile.Supports(supplement.Version, supplement.PackSha256))
            throw new InvalidDataException("Unsupported supplement fingerprint");
        if (sources.SourceSha256 != SupportedProfile.EditorSourceSha256 || sources.EditorVersion != SupportedProfile.Version)
            throw new InvalidDataException("Unsupported editor source fingerprint or version");
    }

    private static (Dictionary<string, byte[]> Content, PackManifest Manifest) BuildPack(EditorSources sources, DataPack supplement)
    {
        var objects = Objects(supplement);
        var rows = Rows(supplement);
        if (objects.Count != sources.Prefabs.Count || rows.Count != sources.Prefabs.Count)
            throw new InvalidDataException("Supplement object count differs from editor");
        using var output = new MemoryStream();
        var table = new StringBuilder();
        foreach (var (id, prefab) in sources.Prefabs.OrderBy(x => x.Key))
        {
            if (!objects.TryGetValue(id, out var item) || !rows.TryGetValue(id, out var row) || row.Kind != prefab.Kind || (prefab.ModelId.HasValue && row.Model != prefab.ModelId.Value) || string.IsNullOrEmpty(item.Name))
                throw new InvalidDataException($"Supplement differs from editor at object {id}");
            using var entry = new MemoryStream();
            global::Proto.Blob(entry, 1, prefab.Body);
            global::Proto.Blob(entry, 2, Encoding.UTF8.GetBytes(item.Name));
            if (!string.IsNullOrEmpty(item.Icon))
                global::Proto.Blob(entry, 3, Encoding.UTF8.GetBytes(item.Icon));
            global::Proto.Blob(output, 1, entry.ToArray());
            table.Append(id.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(prefab.Kind.ToString(CultureInfo.InvariantCulture)).Append('\t').Append((prefab.ModelId ?? row.Model).ToString(CultureInfo.InvariantCulture)).Append('\t').Append(row.Icon).Append('\n');
        }
        var content = new Dictionary<string, byte[]> { ["BaseCatalog.pb"] = supplement.Files["BaseCatalog.pb"], ["OfficialObjects.pb"] = output.ToArray(), ["EntityCatalog.tsv"] = Encoding.UTF8.GetBytes(table.ToString()), ["node_defs.json"] = sources.NodeJson };
        var hashes = content.ToDictionary(x => x.Key, x => DataPack.Hash(x.Value));
        var manifest = new PackManifest(1, supplement.Version, hashes, DataPack.PackHash(supplement.Version, hashes));
        if (manifest.PackSha256 != SupportedProfile.PackSha256)
            throw new InvalidDataException("Generated pack does not match the preferred verified fingerprint");
        return (content, manifest);
    }

    private static string ValidatePaths(string gameRoot, string supplementRoot, string destination)
    {
        gameRoot = LocalPath(gameRoot);
        supplementRoot = LocalPath(supplementRoot);
        destination = LocalPath(destination);
        CheckAncestors(gameRoot);
        CheckAncestors(supplementRoot);
        if (destination == Path.GetPathRoot(destination))
            throw new IOException("Destination must be a non-root path");
        if (Within(destination, gameRoot) || Within(destination, supplementRoot))
            throw new IOException("Destination is inside an input directory");
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("Destination already exists");
        var parent = Path.GetDirectoryName(destination)!;
        if (!Directory.Exists(parent))
            throw new IOException("Destination parent must exist");
        CheckAncestors(parent);
        return destination;
    }

    private static bool Within(string path, string root) => path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string LocalPath(string path)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new IOException("An absolute local path is required");
        path = Path.GetFullPath(path);
        var root = Path.GetPathRoot(path)!;
        if (path.StartsWith(@"\\") || new DriveInfo(root).DriveType == DriveType.Network)
            throw new IOException("Network paths are not allowed");
        return path;
    }

    private static void CheckAncestors(string path)
    {
        for (var d = new DirectoryInfo(path); d != null; d = d.Parent)
            if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Missing or linked path is not allowed");
    }

    private static void WritePack(string destination, Dictionary<string, byte[]> content, PackManifest manifest, EditorSources sources, DataPack supplement)
    {
        var parent = Path.GetDirectoryName(destination)!;
        var temp = Path.Combine(parent, ".binding-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            foreach (var (name, bytes) in content)
                File.WriteAllBytes(Path.Combine(temp, name), bytes);
            File.WriteAllText(Path.Combine(temp, "manifest.json"), JsonSerializer.Serialize(manifest, DataPack.JsonOptions));
            File.WriteAllText(Path.Combine(temp, "source-record.json"), JsonSerializer.Serialize(new
            {
                manifest.Version,
                manifest.PackSha256,
                baselineSha256 = supplement.PackSha256,
                sources.SourceSha256,
                inspection = Inspect(sources, supplement)
            }, DataPack.JsonOptions));
            _ = DataPack.Load(temp);
            Directory.Move(temp, destination);
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }
}
