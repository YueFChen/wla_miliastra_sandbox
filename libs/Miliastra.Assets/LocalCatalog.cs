using System.Security.Cryptography;
using System.Text.Json;
using Miliastra.Data;

namespace Miliastra.Assets;

/// <summary>Metadata and optional preview references supplied by a local catalog. They do not establish game-version compatibility.</summary>
public sealed record LocalAsset(ResourceRecord Resource, string? PreviewPath, string? PreviewSha256, string Source);

public static class LocalCatalog
{
    public static IReadOnlyList<LocalAsset> Load(string type, string root)
    {
        root = Path.GetFullPath(root);
        string file = type switch
        {
            "sfx" => Path.Combine(root, "catalog.json"),
            "music" => Path.Combine(root, "catalogs", "music.json"),
            "image" => Path.Combine(root, "catalogs", "images.json"),
            "ui_effect" => Path.Combine(root, "catalogs", "effects.json"),
            _ => throw new ArgumentException("Supported local catalog types: sfx, music, image", nameof(type))
        };
        RejectLinks(root, file);
        using var json = JsonDocument.Parse(File.ReadAllBytes(file));
        var records = new List<LocalAsset>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in json.RootElement.GetProperty("entries").EnumerateArray())
        {
            string id = item.GetProperty("id").ToString();
            if (!ulong.TryParse(id, out _) || !keys.Add(id))
                throw new InvalidDataException("Invalid or duplicate local resource ID: " + id);
            string? name = Text(item, "name"), category = Text(item, "category");
            string[]? tags = item.TryGetProperty("tags", out var t) && t.ValueKind == JsonValueKind.Array
                ? t.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : null;
            double? duration = Number(item, "duration_seconds");
            if (duration is null && item.TryGetProperty("attributes", out var attributes))
                duration = Number(attributes, "duration_seconds");
            string? preview = type == "sfx" ? Text(item, "audio_file") :
                item.TryGetProperty("preview", out var p) && p.ValueKind == JsonValueKind.Object ? Text(p, "path") : null;
            string? hash = type == "sfx" ? Text(item, "wav_sha256") : null;
            if (preview is not null && type != "sfx" && item.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
                foreach (var f in files.EnumerateArray())
                    if (Text(f, "path") == preview)
                        hash = Text(f, "sha256");
            // Resource-pack tags are supplied by the local curator; do not present them as native game tags.
            records.Add(new(new(type, id, name, category, duration, OriginalTags: null, ExtendedTags: tags), preview, hash, file));
        }
        return records;
    }

    /// <summary>Resolve a preview only inside its explicit root, reject links and verify its catalog hash.</summary>
    public static string ResolvePreview(string root, LocalAsset asset)
    {
        if (asset.PreviewPath is null || asset.PreviewSha256 is null)
            throw new InvalidDataException("No verifiable local preview");
        root = Path.GetFullPath(root);
        if (Path.IsPathRooted(asset.PreviewPath))
            throw new InvalidDataException("Absolute preview path");
        var path = Path.GetFullPath(Path.Combine(root, asset.PreviewPath));
        if (!path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Preview escapes root");
        var current = root;
        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked root");
        foreach (string part in Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked preview path");
        }
        using var stream = File.OpenRead(path);
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(stream)), asset.PreviewSha256, StringComparison.Ordinal))
            throw new InvalidDataException("Preview hash mismatch");
        return path;
    }
    private static void RejectLinks(string root, string path)
    {
        var current = Path.GetPathRoot(root) ?? throw new InvalidDataException("Invalid root");
        foreach (var part in Path.GetRelativePath(current, path).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked catalog path");
        }
    }
    private static string? Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static double? Number(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) ? n : null;
}
