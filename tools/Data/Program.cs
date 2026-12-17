using System.Text.Json;
using Miliastra.Assets;
using Miliastra.Data;

try
{
    if (args is ["import", var source, var destination, var version])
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
    else if (args is ["diff", var previous, var current])
        Diff(previous, current);
    else
    {
        Console.Error.WriteLine("import <source-dir> <new-pack-dir> <version> | validate <pack-dir> | " +
            "validate-supported <pack-dir> | search <pack-dir> [type] [query] | " +
            "search-local <sfx|music|image> <catalog-root> [query] | diff <old-pack> <new-pack>");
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

static void Diff(string previous, string current)
{
    var before = DataPack.Load(previous);
    var after = DataPack.Load(current);
    var left = before.Records.ToDictionary(r => (r.Type, r.Id));
    var right = after.Records.ToDictionary(r => (r.Type, r.Id));
    Print(new
    {
        from = before.Version,
        to = after.Version,
        added = right.Keys.Except(left.Keys).Select(k => right[k]),
        removed = left.Keys.Except(right.Keys).Select(k => left[k]),
        changed = left.Keys.Intersect(right.Keys).Where(k => left[k] != right[k])
            .Select(k => new { before = left[k], after = right[k] })
    });
}
