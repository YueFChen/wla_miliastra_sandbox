using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Miliastra.Assets;

public sealed record VisualPreviewInput(string Type, string Id, string? ResourceId, string? Reference);
public sealed record VisualPreview(string Type, string Id, string State, string? Name, string? Source, string? Sha256);

/// <summary>Inspects optional local previews. Verification establishes consistency with the local catalog, not the game version.</summary>
public static class VisualPreviews
{
    private const int MaxCatalogBytes = 32 * 1024 * 1024;
    private const long MaxPreviewBytes = 32 * 1024 * 1024;
    private sealed record Entry(string? Name, string? Path, string? Hash, long? Length, uint? Crc, string? ResourceId, bool Conflict = false);

    public static IReadOnlyList<VisualPreview> Inspect(IReadOnlyDictionary<string, string> roots, IEnumerable<VisualPreviewInput> items, bool verify = false)
    {
        var result = new List<VisualPreview>();
        var loaded = new Dictionary<string, Dictionary<string, Entry>?>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            string? kind = item.Type switch
            {
                "image" => "image",
                "ui_effect" => "ui_effect",
                "icon" or "effect" or "object" => "editor_images",
                _ => null
            };
            string? source = kind switch
            {
                "image" => "imageCatalog",
                "ui_effect" => "uiEffectCatalog",
                "editor_images" => "editorExport",
                _ => null
            };
            VisualPreview Row(string state, string? name = null, string? hash = null) => new(item.Type, item.Id, state, name, source, hash);
            if (kind is null || kind == "editor_images" && string.IsNullOrEmpty(item.Reference))
            {
                result.Add(Row("notApplicable"));
                continue;
            }
            if (!roots.TryGetValue(kind, out string? root) || string.IsNullOrWhiteSpace(root))
            {
                result.Add(Row("notConfigured"));
                continue;
            }
            if (!loaded.TryGetValue(kind, out var index))
            {
                try
                {
                    index = kind == "editor_images" ? LoadEditor(root) : LoadUi(kind, root);
                }
                catch (Exception e) when (IsExpected(e)) { index = null; }
                loaded.Add(kind, index);
            }
            if (index is null)
            {
                result.Add(Row("unavailable"));
                continue;
            }
            string key = kind == "editor_images" ? item.Reference! : item.Id;
            if (kind == "editor_images" && !ValidRelative(key))
            {
                result.Add(Row("mismatch"));
                continue;
            }
            if (!index.TryGetValue(key, out var entry))
            {
                result.Add(Row("missing"));
                continue;
            }
            if (entry.Conflict || kind == "image" && item.ResourceId != item.Id || kind == "ui_effect" && (string.IsNullOrEmpty(item.ResourceId) || item.ResourceId != entry.ResourceId))
            {
                result.Add(Row("mismatch"));
                continue;
            }
            if (entry.Path is null || entry.Hash is null && kind != "editor_images" || kind == "editor_images" && (entry.Crc is null || entry.Length is null))
            {
                result.Add(Row("unavailable", entry.Name));
                continue;
            }
            try
            {
                // Validate even when bytes are not requested, so listed never endorses an unsafe path.
                string path = Resolve(root, entry.Path, verify);
                if (!verify)
                {
                    result.Add(Row("listed", entry.Name));
                    continue;
                }
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length > MaxPreviewBytes)
                    throw new InvalidDataException("Preview too large");
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                uint crc = 0xffffffff;
                long size = 0;
                byte[] buffer = new byte[65536];
                int read;
                while ((read = stream.Read(buffer)) != 0)
                {
                    size += read;
                    if (size > MaxPreviewBytes)
                        throw new InvalidDataException("Preview too large");
                    sha.AppendData(buffer, 0, read);
                    if (kind == "editor_images")
                    for (int i = 0; i < read; i++)
                    {
                        crc ^= buffer[i];
                        for (int bit = 0; bit < 8; bit++)
                            crc = (crc >> 1) ^ (0xedb88320u & (uint)-(int)(crc & 1));
                    }
                }
                string hash = Convert.ToHexStringLower(sha.GetHashAndReset());
                bool ok = kind == "editor_images" ? size == entry.Length && ~crc == entry.Crc : string.Equals(hash, entry.Hash, StringComparison.OrdinalIgnoreCase);
                result.Add(ok ? Row("verified", entry.Name, hash) : Row("mismatch", entry.Name));
            }
            catch (FileNotFoundException) { result.Add(Row("missing", entry.Name)); }
            catch (DirectoryNotFoundException) { result.Add(Row("missing", entry.Name)); }
            catch (Exception e) when (IsExpected(e)) { result.Add(Row("unavailable", entry.Name)); }
        }
        return result;
    }

    private static Dictionary<string, Entry> LoadUi(string type, string root)
    {
        string path = Resolve(root, type == "image" ? "catalogs/images.json" : "catalogs/effects.json", true);
        using var json = JsonDocument.Parse(ReadBounded(path));
        var map = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var item in json.RootElement.GetProperty("entries").EnumerateArray())
        {
            string id = item.GetProperty("id").ToString();
            if (!ulong.TryParse(id, out _))
                throw new InvalidDataException("Invalid ID");
            string? name = Text(item, "name");
            if (name is not null && (name.Contains('/') || name.Contains('\\') || name.Contains(':')))
                name = null;
            string? preview = item.TryGetProperty("preview", out var p) && p.ValueKind == JsonValueKind.Object ? Text(p, "path") : null;
            string? hash = null;
            int count = 0;
            if (preview is not null && item.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
                foreach (var file in files.EnumerateArray())
                if (Text(file, "path") == preview)
                {
                    hash = Text(file, "sha256");
                    count++;
                }
            string? resource = item.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("asset_resource_id", out var rid) ? rid.ToString() : null;
            bool conflict = count > 1 || preview is not null && !ValidRelative(preview) || hash is not null && (hash.Length != 64 || !hash.All(Uri.IsHexDigit));
            Add(map, id, new(name, preview, hash, null, null, resource, conflict));
        }
        return map;
    }

    private static Dictionary<string, Entry> LoadEditor(string root)
    {
        string path = Resolve(root, "image-manifest.csv", true);
        var rows = ParseCsv(Encoding.UTF8.GetString(ReadBounded(path)).TrimStart('\ufeff'));
        if (rows.Count == 0)
            throw new InvalidDataException("Empty manifest");
        var header = rows[0];
        int package = header.IndexOf("Package"), key = header.IndexOf("PackagePath"), lib = header.IndexOf("LibraryPath"), bytes = header.IndexOf("Bytes"), crc = header.IndexOf("CRC32");
        if (new[] { package, key, lib, bytes, crc }.Any(i => i < 0) || header.Distinct(StringComparer.Ordinal).Count() != header.Count)
            throw new InvalidDataException("Invalid manifest header");
        var map = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var row in rows.Skip(1))
        {
            if (row.Count != header.Count)
                throw new InvalidDataException("Invalid manifest row");
            if (row[package] != "assets.bin" || !row[key].EndsWith(".png", StringComparison.Ordinal))
                continue;
            string reference = row[key][..^4];
            bool valid = ValidRelative(reference) && row[lib] == "assets.bin/" + row[key] && long.TryParse(row[bytes], NumberStyles.None, CultureInfo.InvariantCulture, out long _) && uint.TryParse(row[crc], NumberStyles.None, CultureInfo.InvariantCulture, out uint _);
            long.TryParse(row[bytes], NumberStyles.None, CultureInfo.InvariantCulture, out long length);
            uint.TryParse(row[crc], NumberStyles.None, CultureInfo.InvariantCulture, out uint checksum);
            Add(map, reference, new(Path.GetFileName(reference), row[lib], null, length, checksum, null, !valid));
        }
        return map;
    }

    private static void Add(Dictionary<string, Entry> map, string key, Entry entry)
    {
        if (!map.TryAdd(key, entry))
            map[key] = entry with
            {
                Conflict = true
            };
    }
    private static string? Text(JsonElement item, string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static bool ValidRelative(string path) => path.Length is > 0 and <= 2048 && !path.Contains('\\') && !path.Contains(':') && !path.StartsWith('/') && path.Split('/').All(p => p.Length > 0 && p != "." && p != "..");
    private static string Resolve(string root, string relative, bool requireFile)
    {
        if (!Path.IsPathFullyQualified(root) || root.StartsWith(@"\\", StringComparison.Ordinal) || !ValidRelative(relative))
            throw new InvalidDataException("Invalid path");
        root = Path.GetFullPath(root);
        string drive = Path.GetPathRoot(root) ?? throw new InvalidDataException("Invalid root");
        if (OperatingSystem.IsWindows() && new DriveInfo(drive).DriveType is DriveType.Network or DriveType.NoRootDirectory)
            throw new InvalidDataException("Nonlocal root");
        string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Path outside root");
        string current = Path.GetPathRoot(full) ?? throw new InvalidDataException("Invalid root");
        string[] parts = Path.GetRelativePath(current, full).Split(Path.DirectorySeparatorChar);
        foreach (string part in parts)
        {
            current = Path.Combine(current, part);
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Linked path");
            }
            catch (FileNotFoundException) when (!requireFile) { break; }
            catch (DirectoryNotFoundException) when (!requireFile) { break; }
        }
        return full;
    }
    private static byte[] ReadBounded(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxCatalogBytes)
            throw new InvalidDataException("Catalog too large");
        using var output = new MemoryStream();
        byte[] buffer = new byte[65536];
        int read;
        while ((read = stream.Read(buffer)) != 0)
        {
            if (output.Length + read > MaxCatalogBytes)
                throw new InvalidDataException("Catalog too large");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
    private static bool IsExpected(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or NotSupportedException or OverflowException;
    private static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false, closed = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = false;
                        closed = true;
                    }
                }
                else
                    field.Append(c);
                continue;
            }
            if (c == '"' && field.Length == 0 && !closed)
            {
                quoted = true;
                continue;
            }
            if (c == ',' || c == '\n' || c == '\r')
            {
                row.Add(field.ToString());
                field.Clear();
                closed = false;
                if (c != ',')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                        i++;
                    rows.Add(row);
                    row = new();
                }
                continue;
            }
            if (closed || c == '"')
                throw new InvalidDataException("Malformed CSV");
            field.Append(c);
        }
        if (quoted)
            throw new InvalidDataException("Malformed CSV");
        if (row.Count > 0 || field.Length > 0 || closed)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }
        return rows;
    }
}
