using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Miliastra.Data;

namespace Miliastra.Assets;

public sealed record AudioSourceAuditResult(
    string GameVersion, string EditorVersion, int Files, int MusicMedia, int UniqueMusicMedia,
    int BankMedia, int StreamedMedia, int? IndexedSfx, int? MatchedSfx, int? AmbiguousSfx, int? MissingSfx);

public static class AudioSourceAudit
{
    public static AudioSourceAuditResult Inspect(string gameRoot, string? sfxRoot = null)
    {
        var source = EditorSources.Load(gameRoot);
        string directory = Path.Combine(Path.GetFullPath(gameRoot), "YuanShen_Data", "StreamingAssets", "AudioAssets", "BeyondUGC");
        CheckPath(directory);
        var hashes = sfxRoot is null ? null : ReadSfx(sfxRoot);
        var matches = hashes?.Distinct(StringComparer.Ordinal).ToDictionary(x => x, _ => 0, StringComparer.Ordinal);
        var music = new HashSet<string>(StringComparer.Ordinal);
        int banks = 0, streamed = 0, musicCount = 0, files = 0;
        var paths = SelectPackages(directory);
        var initial = paths.Select(path =>
        {
            CheckPath(path);
            var info = new FileInfo(path);
            return (Path: path, Size: info.Length, Modified: info.LastWriteTimeUtc);
        }).ToArray();
        foreach (var path in paths)
        {
            CheckPath(path);
            string name = Path.GetFileName(path);
            bool isMusic = name.StartsWith("BeydMusic", StringComparison.OrdinalIgnoreCase);
            int count = Scan(path, isMusic || matches is not null, hash =>
            {
                CountHash(isMusic, hash, music, matches);
            });
            if (isMusic)
                musicCount += count;
            else if (name.StartsWith("BeydBanks", StringComparison.OrdinalIgnoreCase))
                banks += count;
            else
                streamed += count;
            files++;
        }
        CheckPath(directory);
        var finalPaths = SelectPackages(directory);
        if (!paths.SequenceEqual(finalPaths, StringComparer.Ordinal))
            throw new InvalidDataException("Audio package list changed during inspection");
        foreach (var item in initial)
            CheckUnchanged(item.Path, item.Size, item.Modified);
        int? matched = hashes?.Count(x => matches![x] > 0);
        int? ambiguous = hashes?.Count(x => matches![x] > 1);
        return new(source.GameVersion, source.EditorVersion, files, musicCount, music.Count, banks, streamed,
            hashes?.Count, matched, ambiguous, hashes is null ? null : hashes.Count - matched);
    }

    internal static void CountHash(bool isMusic, string hash, HashSet<string> music, Dictionary<string, int>? matches)
    {
        if (isMusic)
            music.Add(hash);
        else if (matches is not null && matches.ContainsKey(hash))
            matches[hash]++;
    }
    internal static string[] SelectPackages(string directory)
    {
        var groups = new Dictionary<string, SortedSet<int>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Banks"] = new(),
            ["Music"] = new(),
            ["Streamed"] = new()
        };
        var paths = new List<string>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.pck", SearchOption.TopDirectoryOnly))
        {
            var match = Regex.Match(Path.GetFileName(path), @"^Beyd(Banks|Music|Streamed)([0-9]+)\.pck$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success)
                continue;
            if (!int.TryParse(match.Groups[2].Value, out int index) || !groups[match.Groups[1].Value].Add(index))
                throw new InvalidDataException("Invalid or duplicate package sequence number");
            paths.Add(path);
        }
        foreach (var group in groups.Values)
        {
            int expected = 0;
            foreach (int number in group)
                if (number != expected++)
                    throw new InvalidDataException("Audio package sequence has a gap");
            if (expected == 0)
                throw new InvalidDataException("Audio package class missing");
        }
        return paths.Order(StringComparer.Ordinal).ToArray();
    }
    private static List<string> ReadSfx(string root)
    {
        if (!Path.IsPathFullyQualified(root) || root.StartsWith(@"\\") || root.StartsWith("//"))
            throw new InvalidDataException("Local absolute catalog root required");
        root = Path.GetFullPath(root);
        if (new DriveInfo(Path.GetPathRoot(root)!).DriveType is DriveType.Network or DriveType.NoRootDirectory)
            throw new InvalidDataException("Network path forbidden");
        string file = Path.Combine(root, "catalog.json");
        CheckPath(file);
        var before = new FileInfo(file);
        long size = before.Length;
        var modified = before.LastWriteTimeUtc;
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
        using var doc = JsonDocument.Parse(stream);
        var result = new List<string>();
        foreach (var item in doc.RootElement.GetProperty("entries").EnumerateArray())
        {
            string? hash = item.TryGetProperty("wem_sha256", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() : null;
            if (hash is null || !Regex.IsMatch(hash, "^[0-9a-fA-F]{64}$"))
                throw new InvalidDataException("Invalid WEM digest");
            result.Add(hash.ToLowerInvariant());
        }
        CheckUnchanged(file, size, modified);
        return result;
    }

    // Scan in bounded chunks. Only validated RIFF/WAVE/fmt extents are hashed.
    internal static int Scan(string path, bool hash, Action<string> accept)
    {
        var info = new FileInfo(path);
        long size = info.Length;
        var modified = info.LastWriteTimeUtc;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        using var media = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.RandomAccess);
        byte[] buffer = new byte[(1 << 20) + 20];
        byte[] hashBuffer = new byte[65536];
        int count = 0;
        long offset = 0;
        while (offset + 20 <= size)
        {
            stream.Position = offset;
            int got = stream.ReadAtLeast(buffer, (int)Math.Min(buffer.Length, size - offset), throwOnEndOfStream: true);
            int scanEnd = got - 20;
            for (int i = 0; i <= scanEnd; i++)
            {
                int next = buffer.AsSpan(i, scanEnd - i + 1).IndexOf((byte)'R');
                if (next < 0)
                    break;
                i += next;
                var span = buffer.AsSpan(i);
                if (!span[..4].SequenceEqual("RIFF"u8) || !span.Slice(8, 4).SequenceEqual("WAVE"u8) || !span.Slice(12, 4).SequenceEqual("fmt "u8))
                    continue;
                long length = (long)BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(4, 4)) + 8;
                uint fmtSize = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(16, 4));
                if (length < 20 || fmtSize > length - 20 || length > size - offset - i)
                    continue;
                long start = offset + i;
                if (hash)
                {
                    media.Position = start;
                    using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    long remaining = length;
                    while (remaining > 0)
                    {
                        int n = media.Read(hashBuffer, 0, (int)Math.Min(hashBuffer.Length, remaining));
                        if (n == 0)
                            throw new EndOfStreamException();
                        digest.AppendData(hashBuffer, 0, n);
                        remaining -= n;
                    }
                    accept(Convert.ToHexStringLower(digest.GetHashAndReset()));
                }
                count++;
            }
            offset += scanEnd + 1;
        }
        CheckUnchanged(path, size, modified);
        return count;
    }
    private static void CheckPath(string path)
    {
        string full = Path.GetFullPath(path), root = Path.GetPathRoot(full)!;
        string current = root;
        foreach (string part in full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked source forbidden");
        }
    }
    private static void CheckUnchanged(string path, long length, DateTime modified)
    {
        CheckPath(path);
        var info = new FileInfo(path);
        if (info.Length != length || info.LastWriteTimeUtc != modified)
            throw new InvalidDataException("Source changed during inspection");
    }
}
