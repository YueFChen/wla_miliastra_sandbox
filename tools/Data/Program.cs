using System.Text.Json;
using System.Globalization;
using Miliastra.Assets;
using Miliastra.Data;

try
{
    if (args is ["check-version", var versionGame])
        Print(EditorSources.CheckVersion(versionGame));
    else if (args is ["index-visual", var visualGame, var configRoot, var visualOutput])
        Print(VisualBindings.Build(visualGame, configRoot, visualOutput));
    else if (args is ["query-visual", var visualIndex])
        Print(VisualBindings.Query(visualIndex, null));
    else if (args is ["index-audio", var gameRoot, var excelDirectory, var outputFile])
        Print(AudioBindings.Build(gameRoot, excelDirectory, outputFile));
    else if (args is ["query-audio", var indexFile])
        Print(AudioBindings.Query(indexFile, null));
    else if (args.Length is 2 or 3 && args[0] == "inspect-audio")
        Print(AudioSourceAudit.Inspect(args[1], args.ElementAtOrDefault(2)));
    else if (args.Length is 2 or 3 && args[0] == "inspect-game")
        Print(EditorBinding.Inspect(EditorSources.Load(args[1]), args.Length == 3 ? EditorBinding.LoadSupplement(args[2]) : null));
    else if (args is ["source-node", var nodeGame, var sourceNode])
        Print(NodeCatalog.Parse(EditorSources.Load(nodeGame).NodeJson).Find(sourceNode) ?? throw new InvalidDataException("Unknown node ID"));
    else if (args is ["source-object", var objectGame, var sourceObject])
    {
        var sources = EditorSources.Load(objectGame);
        if (!long.TryParse(sourceObject, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || !sources.Prefabs.TryGetValue(id, out var prefab))
            throw new InvalidDataException("Unknown object ID");
        Print(new
        {
            prefab.Id,
            prefab.Kind,
            prefab.ModelId
        });
    }
    else if (args is ["bind-game", var bindGame, var supplement, var bindDestination])
        Print(EditorBinding.Bind(EditorSources.Load(bindGame), EditorBinding.LoadSupplement(supplement), bindGame, supplement, bindDestination));
    else if (args is ["import", var source, var destination, var version])
        Import(source, destination, version);
    else if (args is ["validate", var directory])
        Describe(DataPack.Load(directory));
    else if (args is ["validate-supported", var supportedDirectory])
        Describe(DataPack.LoadSupported(supportedDirectory));
    else if (args.Length is >= 2 and <= 4 && args[0] == "search")
        Print(DataPack.Load(args[1]).Search(args.ElementAtOrDefault(2), args.ElementAtOrDefault(3), 100));
    else if (args.Length is >= 3 and <= 4 && args[0] == "search-local")
    {
        string? query = args.ElementAtOrDefault(3);
        var rows = LocalCatalog.Load(args[1], args[2]).Where(x =>
            string.IsNullOrEmpty(query) || x.Resource.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (x.Resource.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (x.Resource.ExtendedTags?.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase)) ?? false)).Take(100);
        Print(rows);
    }
    else if (args.Length is 3 or 4 && args[0] == "audit" && (args.Length == 3 || args[3] == "--verify"))
    {
        var config = AssetSourceConfig.Read(args[2]);
        var audit = AssetCoverage.Audit(DataPack.Load(args[1]), config.Roots, args.Length == 4);
        Print(new
        {
            audit.Summary,
            audit.Items,
            configWarnings = config.Warnings,
            audit.Warnings
        });
    }
    else if (args is ["node", var nodePack, var nodeId])
        Print(NodeCatalog.Parse(DataPack.Load(nodePack).Files["node_defs.json"]).Find(nodeId) ?? throw new InvalidDataException("Unknown node ID"));
    else if (args is ["diff", var previous, var current])
        Diff(previous, current);
    else
    {
        Console.Error.WriteLine("index-visual <game-root> <config-root> <new-output-file> | query-visual <index-file> | index-audio <game-root> <excel-directory> <new-output-file> | query-audio <index-file> | inspect-audio <game-root> [sfx-root] | inspect-game <game-root> [approved-pack] | " +
            "source-node <game-root> <id> | source-object <game-root> <id> | bind-game <game-root> <supplement-pack> <new-destination> | " +
            "import <source-dir> <new-pack-dir> <version> | validate <pack-dir> | " +
            "validate-supported <pack-dir> | search <pack-dir> [type] [query] | " +
            "search-local <sfx|music|image> <catalog-root> [query] | diff <old-pack> <new-pack> | " +
            "node <pack> <id> | audit <pack> <asset-sources.json> [--verify]");
        return 2;
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static void Import(string source, string destination, string version)
{
    source = Path.GetFullPath(source);
    destination = Path.GetFullPath(destination);
    if (string.IsNullOrWhiteSpace(version) || version.Contains('\n') || version.Contains('\r'))
        throw new ArgumentException("Invalid version");
    if (Directory.Exists(destination) || File.Exists(destination))
        throw new IOException("Destination already exists");
    var content = new Dictionary<string, byte[]>();
    var hashes = new Dictionary<string, string>();
    foreach (var name in DataPack.RequiredFiles)
    {
        var path = Path.Combine(source, name);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked input not allowed");
        var bytes = File.ReadAllBytes(path);
        content[name] = bytes;
        hashes[name] = DataPack.Hash(bytes);
    }
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
    string temporary = destination + ".tmp-" + Guid.NewGuid().ToString("N");
    try
    {
        Directory.CreateDirectory(temporary);
        foreach (var (name, bytes) in content)
            File.WriteAllBytes(Path.Combine(temporary, name), bytes);
        var manifest = new PackManifest(1, version, hashes, DataPack.PackHash(version, hashes));
        File.WriteAllText(Path.Combine(temporary, "manifest.json"), JsonSerializer.Serialize(manifest, DataPack.JsonOptions));
        _ = DataPack.Load(temporary);
        Directory.Move(temporary, destination);
    }
    finally
    {
        if (Directory.Exists(temporary))
            Directory.Delete(temporary, true);
    }
    Console.WriteLine($"Imported {version} to {destination}");
}

static void Describe(DataPack pack) => Print(new { pack.Version, pack.PackSha256, count = pack.Records.Count });
static void Print<T>(T value) => Console.WriteLine(JsonSerializer.Serialize(value, DataPack.JsonOptions));

static void Diff(string previous, string current) => Print(DataDiff.Compare(DataPack.Load(previous), DataPack.Load(current)));
