using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Miliastra.Data;

namespace Miliastra.Assets;

public sealed record AudioBindingItem(string Type, string Id, string? Name, string EventName, uint EventId, string Status, IReadOnlyList<NativeAudioMedia> Media, bool IsComplete);
public sealed record AudioBindingSummary(string Type, int Total, int Bound, int Ambiguous, int Unresolved);
public sealed record AudioBindingBuildResult(string Version, string SourceSha256, string IndexSha256, string ConfigCommit, IReadOnlyList<AudioBindingSummary> Summary);
public sealed record AudioBindingQueryResult(string Version, string SourceSha256, string IndexSha256, string ConfigCommit, IReadOnlyList<AudioBindingSummary> Summary, int Total, int Offset, IReadOnlyList<AudioBindingItem> Items, string Snapshot = "verified index snapshot");
internal sealed record AudioBindingSnapshot(string Version, string SourceSha256, string ConfigCommit, IReadOnlyList<AudioBindingItem> Items);

/// <summary>Offline deterministic bindings for the verified local 7.3 profile. Query reads a pinned snapshot, not live game data.</summary>
public static class AudioBindings
{
    private static string Commit => SupportedProfile.AudioConfigCommit;
    private const int MaxTable = 4 * 1024 * 1024, MaxIndex = 64 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private sealed record Stamp(string Path, long Length, DateTime Modified);

    public static AudioBindingBuildResult Build(string gameRoot, string excelDirectory, string outputFile)
    {
        string root = Local(gameRoot), excel = Local(excelDirectory), output = Local(outputFile);
        CheckPath(root);
        CheckPath(excel);
        _ = EditorSources.Load(root);
        if (Inside(output, root) || Inside(output, excel))
            throw new InvalidDataException("Output must be outside source directories");
        string parent = Path.GetDirectoryName(output) ?? throw new InvalidDataException("Output parent required");
        CheckPath(parent);
        if (File.Exists(output) || Directory.Exists(output))
            throw new IOException("Output already exists");
        string directory = Path.Combine(root, "YuanShen_Data", "StreamingAssets", "AudioAssets", "BeyondUGC");
        CheckPath(directory);
        var paths = AudioSourceAudit.SelectPackages(directory);
        if (paths.Length != 24)
            throw new InvalidDataException("Unsupported package count");
        var before = paths.Select(Capture).ToArray();
        var source = Hash(Encoding.UTF8.GetBytes(string.Concat(before.Select(x => Path.GetFileName(x.Path) + "\t" + HashFile(x.Path) + "\n"))));
        if (source != SupportedProfile.AudioSourceSha256)
            throw new InvalidDataException("Unsupported audio package fingerprint");
        var entries = new List<(string Type, string Id, string Event)>();
        ReadTable(excel, "BeyondAudioSFXExcelConfigData.json", "EDHEEJECKKO", "sfx", SupportedProfile.AudioSfxTableSha256, entries);
        ReadTable(excel, "BeyondAudioMusicLibExcelConfigData.json", "bgmID", "music", SupportedProfile.AudioMusicTableSha256, entries);
        var collisions = entries.GroupBy(x => EventId(x.Event)).Where(g => g.Select(x => x.Event.ToLowerInvariant()).Distinct(StringComparer.Ordinal).Skip(1).Any()).Select(g => g.Key).ToHashSet();
        var native = NativeAudioIndex.Load(root);
        var cache = new Dictionary<uint, NativeAudioEventResult>();
        var items = new List<AudioBindingItem>();
        foreach (var entry in entries.OrderBy(x => x.Type, StringComparer.Ordinal).ThenBy(x => x.Id, StringComparer.Ordinal))
        {
            uint id = EventId(entry.Event);
            if (!cache.TryGetValue(id, out var found))
                cache[id] = found = native.FindEvent(id);
            var media = found.Media.OrderBy(m => m.Package, StringComparer.Ordinal).ThenBy(m => m.Offset).ThenBy(m => m.Length).ThenBy(m => m.MediaId).ThenBy(m => m.LanguageId).ThenBy(m => m.ActionId).ThenBy(m => m.SoundId).ThenBy(m => m.TrackId).ThenBy(m => m.Source, StringComparer.Ordinal).ThenBy(m => m.Sha256, StringComparer.Ordinal).ToArray();
            string status = Classify(entry.Type, found.IsComplete, collisions.Contains(id), media);
            items.Add(new(entry.Type, entry.Id, null, entry.Event, id, status, media, found.IsComplete));
        }
        if (!paths.SequenceEqual(AudioSourceAudit.SelectPackages(directory), StringComparer.Ordinal))
            throw new InvalidDataException("Package set changed");
        foreach (var stamp in before)
            Verify(stamp);
        var snapshot = new AudioBindingSnapshot(SupportedProfile.Version, source, Commit, items);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, Json);
        if (bytes.Length > MaxIndex)
            throw new InvalidDataException("Index too large");
        string indexHash = Hash(bytes);
        if (indexHash != SupportedProfile.AudioIndexSha256)
            throw new InvalidDataException("Generated audio index fingerprint is unsupported: " + indexHash);
        CheckPath(parent);
        using (var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            stream.Write(bytes);
        return new(snapshot.Version, source, indexHash, Commit, Summarize(items));
    }

    public static AudioBindingQueryResult Query(string indexFile, DataPack? pack, string? type = null, string? status = null, string? query = null, int offset = 0, int limit = 20)
    {
        if (offset < 0 || limit is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(offset));
        if (type is not null && type is not ("sfx" or "music"))
            throw new ArgumentException("Invalid audio type", nameof(type));
        if (status is not null && status is not ("bound" or "ambiguous" or "unresolved"))
            throw new ArgumentException("Invalid status", nameof(status));
        if (pack is not null && !SupportedProfile.Supports(pack.Version, pack.PackSha256))
            throw new InvalidDataException("Unsupported data pack");
        string path = Local(indexFile);
        var stamp = Capture(path);
        if (stamp.Length > MaxIndex)
            throw new InvalidDataException("Index too large");
        byte[] bytes = File.ReadAllBytes(path);
        Verify(stamp);
        string hash = Hash(bytes);
        if (hash != SupportedProfile.AudioIndexSha256)
            throw new InvalidDataException("Unsupported or modified audio index");
        var snapshot = JsonSerializer.Deserialize<AudioBindingSnapshot>(bytes, Json) ?? throw new InvalidDataException("Invalid index");
        if (snapshot.Version != SupportedProfile.Version || snapshot.SourceSha256 != SupportedProfile.AudioSourceSha256 || snapshot.ConfigCommit != Commit || snapshot.Items is null)
            throw new InvalidDataException("Incorrect audio index version");
        var names = pack?.Records.Where(r => r.Type is "music" or "sfx").ToDictionary(r => (r.Type, r.Id), r => r.Name);
        var all = snapshot.Items.Select(x => x with { Name = names is not null && names.TryGetValue((x.Type, x.Id), out var name) ? name : null }).ToArray();
        query = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        bool Contains(string? x) => query is null || x?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
        var filtered = all.Where(x => (type is null || x.Type == type) && (status is null || x.Status == status) &&
            (query is null || Contains(x.Id) || Contains(x.Name) || Contains(x.EventName) || Contains(x.EventId.ToString()) || x.Media.Any(m => Contains(m.MediaId.ToString()))))
            .OrderBy(x => query is not null && x.Id.Equals(query, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(x => x.Type, StringComparer.Ordinal).ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();
        return new(snapshot.Version, snapshot.SourceSha256, hash, snapshot.ConfigCommit, Summarize(all), filtered.Length, offset, filtered.Skip(offset).Take(limit).ToArray());
    }

    internal static string Classify(string type, bool complete, bool collision, IReadOnlyList<NativeAudioMedia> media)
    {
        int locations = media.Select(m => (m.Package, m.Offset, m.Length, m.MediaId)).Distinct().Count();
        bool validType = media.All(m => type == "music" ? m.Package.StartsWith("BeydMusic", StringComparison.Ordinal) : m.Package.StartsWith("BeydBanks", StringComparison.Ordinal) || m.Package.StartsWith("BeydStreamed", StringComparison.Ordinal));
        return !complete || locations == 0 || !validType || collision ? "unresolved" : locations == 1 ? "bound" : "ambiguous";
    }

    private static AudioBindingSummary[] Summarize(IEnumerable<AudioBindingItem> items) => items.GroupBy(x => x.Type).OrderBy(x => x.Key, StringComparer.Ordinal)
        .Select(g => new AudioBindingSummary(g.Key, g.Count(), g.Count(x => x.Status == "bound"), g.Count(x => x.Status == "ambiguous"), g.Count(x => x.Status == "unresolved"))).ToArray();
    private static void ReadTable(string root, string name, string idField, string type, string expected, List<(string Type, string Id, string Event)> target)
    {
        string path = Path.Combine(root, name);
        var stamp = Capture(path);
        if (stamp.Length > MaxTable)
            throw new InvalidDataException("Table too large");
        byte[] data = File.ReadAllBytes(path);
        Verify(stamp);
        if (Hash(data) != expected)
            throw new InvalidDataException("Unsupported configuration table");
        using var doc = JsonDocument.Parse(data);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            string id = row.GetProperty(idField).GetUInt32().ToString(System.Globalization.CultureInfo.InvariantCulture);
            string ev = row.GetProperty("KHLACKJCIEP").GetString() ?? throw new InvalidDataException("Missing event");
            if (!ids.Add(id) || ev.Length == 0 || ev.Any(c => c > 127))
                throw new InvalidDataException("Invalid event table");
            target.Add((type, id, ev));
        }
    }
    internal static uint EventId(string value)
    {
        uint h = 2166136261;
        foreach (char c in value)
        {
            if (c > 127)
                throw new InvalidDataException("Non-ASCII event name");
            h = unchecked((h * 16777619) ^ (uint)(c is >= 'A' and <= 'Z' ? c + 32 : c));
        }
        return h;
    }
    private static string Local(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//"))
            throw new InvalidDataException("Local absolute path required");
        string full = Path.GetFullPath(path);
        if (new DriveInfo(Path.GetPathRoot(full)!).DriveType is DriveType.Network or DriveType.NoRootDirectory)
            throw new InvalidDataException("Network path forbidden");
        return full;
    }
    private static bool Inside(string path, string root)
    {
        string relative = Path.GetRelativePath(root, path);
        return relative == "." || (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }
    private static void CheckPath(string path)
    {
        string root = Path.GetPathRoot(path)!, current = root;
        foreach (var part in path[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked path forbidden");
        }
    }
    private static Stamp Capture(string path)
    {
        CheckPath(path);
        var f = new FileInfo(path);
        return new(path, f.Length, f.LastWriteTimeUtc);
    }
    private static void Verify(Stamp stamp)
    {
        var now = Capture(stamp.Path);
        if (now.Length != stamp.Length || now.Modified != stamp.Modified)
            throw new InvalidDataException("Source changed during read");
    }
    private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    private static string HashFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
