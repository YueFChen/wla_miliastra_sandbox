using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Miliastra.Data;

public sealed record EditorPrefab(long Id, int Kind, long? ModelId, byte[] Body);

public sealed class EditorSources
{
    public string GameVersion { get; private init; } = "";
    public string EditorVersion { get; private init; } = "";
    public string SourceSha256 { get; private init; } = "";
    public int InputFiles
    {
        get; private init;
    }
    public byte[] NodeJson { get; private init; } = [];
    public IReadOnlyDictionary<long, EditorPrefab> Prefabs { get; private init; } = new Dictionary<long, EditorPrefab>();

    private const string Prefix = "BeyondAssets/BeyondAssistEditor/";
    private const int ConfigLimit = 64 * 1024;
    private const int ManifestLimit = 8 * 1024 * 1024;
    private const int SourceLimit = 4 * 1024 * 1024;
    private const int DllLimit = 64 * 1024 * 1024;
    private const long TotalLimit = 96L * 1024 * 1024;
    private static readonly string[] Sources = ["Resource/Json/Beyond/Node/", "Resource/Json/TextMap/CHS/", "Resource/Json/Beyond/Official/OfficialPrefab/"];
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static EditorSources Load(string gameRoot)
    {
        var root = ValidateRoot(gameRoot);
        var versions = ReadVersions(ReadFile(Path.Combine(root, "config.ini"), ConfigLimit));
        var listed = ReadManifest(ReadFile(Path.Combine(root, "beyond_pkg_version"), ManifestLimit));
        var selected = SelectSources(listed);
        VerifyDirectories(root, selected);
        var (content, sourceHash, count) = ReadSources(root, listed, selected);
        return new EditorSources
        {
            GameVersion = versions.Game,
            EditorVersion = versions.Editor,
            SourceSha256 = sourceHash,
            InputFiles = count,
            NodeJson = EditorNodeReader.Read(content),
            Prefabs = EditorPrefabReader.Read(content)
        };
    }

    private static string ValidateRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//"))
            throw new InvalidDataException("A local absolute game root is required");
        var root = Path.GetFullPath(path);
        if (new DriveInfo(Path.GetPathRoot(root)!).DriveType == DriveType.Network)
            throw new InvalidDataException("Network drives are forbidden");
        CheckPath(root);
        return root;
    }

    private static (string Game, string Editor) ReadVersions(byte[] config)
    {
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in StrictUtf8.GetString(config).TrimStart('\uFEFF').Split('\n'))
        {
            var parts = line.Trim().Split('=', 2);
            if (parts.Length != 2)
                continue;
            var key = parts[0].Trim();
            if ((key.Equals("game_version", StringComparison.OrdinalIgnoreCase) || key.Equals("wpf_version", StringComparison.OrdinalIgnoreCase)) &&
                !entries.TryAdd(key, parts[1].Trim()))
                throw new InvalidDataException("Duplicate version");
        }
        if (!entries.TryGetValue("wpf_version", out var editor) || editor != SupportedProfile.Version ||
            !entries.TryGetValue("game_version", out var game) || game != editor[..editor.LastIndexOf('.')])
            throw new InvalidDataException("Unsupported game version");
        return (game, editor);
    }

    private static Dictionary<string, string> ReadManifest(byte[] manifest)
    {
        var listed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in StrictUtf8.GetString(manifest).TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            using var json = JsonDocument.Parse(line);
            var name = json.RootElement.GetProperty("remoteName").GetString() ?? throw new InvalidDataException("Missing path");
            if (!name.StartsWith(Prefix, StringComparison.Ordinal))
                continue;
            var relative = name[Prefix.Length..];
            if (relative.Split('/').Any(x => x.Length == 0 || x == "." || x == ".." || x.Contains('\\') || x.Contains(':')))
                throw new InvalidDataException("Invalid manifest path");
            var hash = json.RootElement.GetProperty("md5").GetString() ?? "";
            if (!Regex.IsMatch(hash, "^[0-9a-fA-F]{32}$") || !listed.TryAdd(relative, hash.ToLowerInvariant()))
                throw new InvalidDataException("Invalid or duplicate manifest entry");
        }
        return listed;
    }

    private static Dictionary<string, string> SelectSources(Dictionary<string, string> listed)
    {
        var selected = listed.Where(x => Sources.Any(s => x.Key.StartsWith(s, StringComparison.OrdinalIgnoreCase)) &&
            x.Key.EndsWith(".mihoyobin", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
        if (Sources.Any(s => !selected.Keys.Any(k => k.StartsWith(s, StringComparison.OrdinalIgnoreCase))) ||
            !listed.TryGetValue("BeyondEditor.dll", out var dllHash) || dllHash != SupportedProfile.EditorDllMd5)
            throw new InvalidDataException("Unsupported editor manifest");
        return selected;
    }

    private static void VerifyDirectories(string root, Dictionary<string, string> selected)
    {
        foreach (var dir in Sources)
        {
            var full = Combine(root, Prefix + dir);
            CheckPath(full);
            var expected = selected.Keys.Where(x => x.StartsWith(dir, StringComparison.OrdinalIgnoreCase))
                .Select(x => x[dir.Length..]).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // Sources are direct children: this also rules out traversal through additional directories.
            if (expected.Any(name => name.Contains('/')))
                throw new InvalidDataException("Unexpected source path");
            var remaining = new HashSet<string>(expected, StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(full, "*.mihoyobin", SearchOption.TopDirectoryOnly))
                if (!remaining.Remove(Path.GetFileName(file)))
                    throw new InvalidDataException("Extra source file");
            if (remaining.Count != 0)
                throw new InvalidDataException("Missing source file");
        }
        CheckPath(Combine(root, Prefix.TrimEnd('/')));
    }

    private static (Dictionary<string, byte[]> Content, string Hash, int Count) ReadSources(
        string root, Dictionary<string, string> listed, Dictionary<string, string> selected)
    {
        var digestRows = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var content = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var relative in selected.Keys.Append("BeyondEditor.dll").Order(StringComparer.Ordinal))
        {
            var isDll = relative == "BeyondEditor.dll";
            // Every parent directory was checked once before the loop; check the file itself on opening.
            var data = ReadFile(Combine(root, Prefix + relative), isDll ? DllLimit : SourceLimit, TotalLimit - total);
            total += data.Length;
            if (Convert.ToHexStringLower(MD5.HashData(data)) != listed[relative])
                throw new InvalidDataException("Editor source hash mismatch: " + relative);
            digestRows.Add(Prefix + relative, Convert.ToHexStringLower(SHA256.HashData(data)));
            if (!isDll)
            {
                for (var i = 0; i < data.Length; i++)
                    data[i] ^= 0xe5;
                content.Add(relative, data);
            }
        }
        var digest = Encoding.UTF8.GetBytes(string.Concat(digestRows.Select(x => x.Key + "\t" + x.Value + "\n")));
        var hash = Convert.ToHexStringLower(SHA256.HashData(digest));
        if (hash != SupportedProfile.EditorSourceSha256)
            throw new InvalidDataException("Editor source fingerprint differs; reverify this version");
        return (content, hash, digestRows.Count);
    }

    private static string Combine(string root, string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static byte[] ReadFile(string path, int limit, long remaining = long.MaxValue)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Reparse points are forbidden");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > limit || stream.Length > remaining)
            throw new InvalidDataException("Editor input exceeds the size limit");
        var data = new byte[checked((int)stream.Length)];
        stream.ReadExactly(data);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Editor input changed while reading");
        return data;
    }

    private static void CheckPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)!;
        var current = root;
        foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (part.Length == 0)
                continue;
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Reparse points are forbidden");
        }
    }
}
