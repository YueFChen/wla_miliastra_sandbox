using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Miliastra.Assets;

public sealed record NativeAudioMedia(
    uint MediaId, string Package, long Offset, long Length, uint LanguageId, string Sha256,
    string Source, uint? ActionId, uint? SoundId, uint? TrackId);
public sealed record NativeAudioEventResult(uint EventId, IReadOnlyList<NativeAudioMedia> Media, bool IsComplete);

/// <summary>Read-only AKPK and Wwise 134 index. Unsupported graph nodes remain explicitly incomplete.</summary>
public sealed class NativeAudioIndex
{
    private sealed record Location(uint Id, string Path, long Offset, long Length, uint Language, string Source);
    private readonly Dictionary<uint, List<Location>> media = new();
    private readonly Dictionary<string, (long Length, DateTime Modified)> snapshots = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, List<Node>> nodes = new();
    private sealed record Node(byte Type, uint[] References, uint? MediaId, bool Supported, uint? Parent = null);
    private const int Limit = 64 * 1024 * 1024;

    public static NativeAudioIndex Load(string gameRoot)
    {
        if (!Path.IsPathFullyQualified(gameRoot) || gameRoot.StartsWith(@"\\") || gameRoot.StartsWith("//"))
            throw new InvalidDataException("Local absolute game root required");
        string root = Path.GetFullPath(gameRoot);
        if (new DriveInfo(Path.GetPathRoot(root)!).DriveType is DriveType.Network or DriveType.NoRootDirectory)
            throw new InvalidDataException("Network path forbidden");
        string directory = Path.Combine(root, "YuanShen_Data", "StreamingAssets", "AudioAssets", "BeyondUGC");
        CheckPath(directory);
        var paths = AudioSourceAudit.SelectPackages(directory);
        var snapshots = paths.Select(p =>
        {
            CheckPath(p);
            var f = new FileInfo(p);
            return (p, f.Length, f.LastWriteTimeUtc);
        }).ToArray();
        var index = new NativeAudioIndex();
        foreach (var (path, length, time) in snapshots)
            index.snapshots.Add(path, (length, time));
        foreach (var path in paths)
            index.ReadPackage(path);
        CheckPath(directory);
        if (!paths.SequenceEqual(AudioSourceAudit.SelectPackages(directory), StringComparer.Ordinal))
            throw new InvalidDataException("Package set changed");
        foreach (var (path, length, time) in snapshots)
        {
            CheckPath(path);
            var f = new FileInfo(path);
            if (f.Length != length || f.LastWriteTimeUtc != time)
                throw new InvalidDataException("Package changed");
        }
        return index;
    }

    public NativeAudioEventResult FindEvent(uint eventId)
    {
        var found = new HashSet<(Location Location, uint? Action, uint Object, byte Type)>();
        int steps = 0;
        var active = new HashSet<uint>();
        bool complete = Visit(eventId, 4, 0, null, null);
        var result = found.OrderBy(x => x.Location.Path, StringComparer.Ordinal)
            .ThenBy(x => x.Location.Offset)
            .Select(x => new NativeAudioMedia(
                x.Location.Id, Path.GetFileName(x.Location.Path), x.Location.Offset,
                x.Location.Length, x.Location.Language, Hash(x.Location), x.Location.Source,
                x.Action, x.Type == 2 ? x.Object : null, x.Type == 11 ? x.Object : null))
            .ToArray();
        return new(eventId, result, complete);
        bool Visit(uint id, byte? expected, int depth, uint? action, uint? parent)
        {
            if (++steps > 10000 || found.Count >= 10000 || depth > 128 || !active.Add(id))
                return false;
            try
            {
                if (!nodes.TryGetValue(id, out var options) || options.Count == 0)
                    return false;
                bool ok = true;
                foreach (var node in options)
                {
                    if ((expected.HasValue && node.Type != expected) ||
                        (!expected.HasValue && node.Type != 2 && node.Type != 10) ||
                        (parent.HasValue && node.Parent != parent) || !node.Supported)
                    {
                        ok = false;
                        continue;
                    }
                    if (node.MediaId is uint m)
                    {
                        if (!media.TryGetValue(m, out var locations) || locations.Count == 0)
                            ok = false;
                        else
                        foreach (var item in locations)
                        {
                            if (found.Count >= 10000)
                            {
                                ok = false;
                                break;
                            }
                            found.Add((item, action, id, node.Type));
                        }
                    }
                    foreach (uint child in node.References)
                    {
                        byte? childType = node.Type == 4 ? (byte)3 : node.Type == 10 ? (byte)11 : null;
                        if (!Visit(child, childType, depth + 1, node.Type == 3 ? id : action,
                                   node.Type == 10 ? id : null))
                            ok = false;
                    }
                }
                return ok;
            }
            finally
            {
                active.Remove(id);
            }
        }
    }

    private void ReadPackage(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.RandomAccess);
        byte[] h = Read(f, 0, 28);
        if (!h.AsSpan(0, 4).SequenceEqual("AKPK"u8) || U(h, 8) != 1)
            throw new InvalidDataException("Unsupported AKPK header");
        uint headerSize = U(h, 4), lang = U(h, 12), bank = U(h, 16), stream = U(h, 20), external = U(h, 24);
        if (headerSize > Limit || 20L + lang + bank + stream + external != headerSize || 8L + headerSize > f.Length)
            throw new InvalidDataException("Invalid AKPK header size");
        long bankOffset = 28L + lang;
        ReadTable(f, path, bankOffset, bank, true);
        ReadTable(f, path, bankOffset + bank, stream, false);
        ReadTable(f, path, bankOffset + bank + stream, external, false);
    }
    private void ReadTable(FileStream f, string path, long offset, uint size, bool banks)
    {
        if (size < 4 || size > Limit)
            throw new InvalidDataException("Invalid package table size");
        var b = Read(f, offset, checked((int)size));
        uint count = U(b, 0);
        if (4L + count * 20L != size)
            throw new InvalidDataException("Unsupported package table");
        for (int i = 0; i < count; i++)
        {
            int p = 4 + i * 20;
            uint id = U(b, p), block = U(b, p + 4), len = U(b, p + 8);
            uint start = U(b, p + 12), language = U(b, p + 16);
            long pos = (long)block * start;
            if (block == 0 || pos > f.Length || len > f.Length - pos)
                throw new InvalidDataException("Invalid package extent");
            if (banks)
                ReadBank(f, path, pos, len, language);
            else
                AddMedia(new(id, path, pos, len, language, "package"));
        }
    }
    private void ReadBank(FileStream f, string path, long start, long length, uint language)
    {
        long end = start + length, cursor = start, dataStart = -1, dataLength = 0;
        var embedded = new List<(uint Id, uint Offset, uint Length)>();
        bool validVersion = false;
        while (cursor + 8 <= end)
        {
            byte[] h = Read(f, cursor, 8);
            uint size = U(h, 4);
            long body = cursor + 8;
            if (size > end - body)
                throw new InvalidDataException("Invalid bank chunk");
            if (h.AsSpan(0, 4).SequenceEqual("BKHD"u8))
            {
                if (size < 4 || U(Read(f, body, 4), 0) != 134)
                    throw new InvalidDataException("Unsupported Wwise bank version");
                validVersion = true;
            }
            else if (h.AsSpan(0, 4).SequenceEqual("DIDX"u8))
            {
                if (size > Limit || size % 12 != 0)
                    throw new InvalidDataException("Invalid DIDX");
                var b = Read(f, body, (int)size);
                for (int i = 0; i < b.Length; i += 12)
                    embedded.Add((U(b, i), U(b, i + 4), U(b, i + 8)));
            }
            else if (h.AsSpan(0, 4).SequenceEqual("DATA"u8))
            {
                dataStart = body;
                dataLength = size;
            }
            else if (h.AsSpan(0, 4).SequenceEqual("HIRC"u8))
            {
                if (!validVersion || size > Limit)
                    throw new InvalidDataException("Unsupported HIRC");
                ReadHirc(Read(f, body, (int)size));
            }
            cursor = body + size;
        }
        if (!validVersion || cursor != end)
            throw new InvalidDataException("Invalid bank structure");
        foreach (var item in embedded)
        {
            if (dataStart < 0 || item.Offset > dataLength || item.Length > dataLength - item.Offset)
                throw new InvalidDataException("Invalid embedded media extent");
            AddMedia(new(item.Id, path, dataStart + item.Offset, item.Length, language, "bank"));
        }
    }
    private void ReadHirc(byte[] b)
    {
        if (b.Length < 4)
            throw new InvalidDataException("Invalid HIRC");
        uint count = U(b, 0);
        int p = 4;
        if (count > b.Length / 9)
            throw new InvalidDataException("Invalid HIRC count");
        for (uint i = 0; i < count; i++)
        {
            if (p > b.Length - 5)
                throw new InvalidDataException("Truncated HIRC");
            byte type = b[p];
            uint len = U(b, p + 1);
            p += 5;
            if (len < 4 || len > b.Length - p)
                throw new InvalidDataException("Invalid HIRC object");
            uint id = U(b, p);
            var s = b.AsSpan(p, (int)len);
            Node n;
            // These layouts are restricted to independently checked Wwise 134 objects in
            // this package set. Other versions or shapes must remain incomplete; offsets
            // in a different layout must never be interpreted as media references.
            if (type == 4 && len >= 5 && 5L + s[4] * 4L == len)
            {
                var refs = new uint[s[4]];
                for (int j = 0; j < refs.Length; j++)
                    refs[j] = U(b, p + 5 + j * 4);
                n = new(type, refs, null, true);
            }
            else if (type == 3 && len >= 10 && s[4] == 3 && s[5] == 4)
                n = new(type, [U(b, p + 6)], null, true);
            else if (type == 2 && len == 44 && (s[8] == 0 || s[8] == 2))
                n = new(type, [], U(b, p + 9), true);
            else if (type == 10 && len == 199 && U(b, p + 120) == 1)
                n = new(type, [U(b, p + 124)], null, true);
            // A single streamed source and a single playlist entry must agree. The
            // track's parent is checked against the segment when traversing the graph.
            else if (type == 11 && len == 110 && s[4] == 0 && U(b, p + 5) == 1 &&
                     U(b, p + 9) == 0x20001 && s[13] == 2 && U(b, p + 23) == 1 &&
                     U(b, p + 14) == U(b, p + 31))
                n = new(type, [], U(b, p + 14), true, U(b, p + 86));
            else
                n = new(type, [], null, false);
            if (!nodes.TryGetValue(id, out var list))
                nodes[id] = list = new();
            if (!list.Any(x => x.Type == n.Type && x.MediaId == n.MediaId &&
                               x.Supported == n.Supported && x.Parent == n.Parent &&
                               x.References.SequenceEqual(n.References)))
                list.Add(n);
            p += (int)len;
        }
        if (p != b.Length)
            throw new InvalidDataException("Trailing HIRC bytes");
    }
    private void AddMedia(Location item)
    {
        if (!media.TryGetValue(item.Id, out var list))
            media[item.Id] = list = new();
        list.Add(item);
    }
    private string Hash(Location item)
    {
        CheckPath(item.Path);
        var info = new FileInfo(item.Path);
        long size = info.Length;
        var time = info.LastWriteTimeUtc;
        if (!snapshots.TryGetValue(item.Path, out var original) || original.Length != size || original.Modified != time)
            throw new InvalidDataException("Package changed since indexing");
        using var f = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.RandomAccess);
        if (item.Offset < 0 || item.Offset > f.Length || item.Length > f.Length - item.Offset)
            throw new InvalidDataException("Media extent changed");
        if (item.Length < 12)
            throw new InvalidDataException("Media is shorter than a RIFF/WAVE header");
        byte[] header = Read(f, item.Offset, 12);
        if (!header.AsSpan(0, 4).SequenceEqual("RIFF"u8) ||
            !header.AsSpan(8, 4).SequenceEqual("WAVE"u8) ||
            (long)U(header, 4) + 8 != item.Length)
            throw new InvalidDataException("Media is not a complete RIFF/WAVE extent");
        f.Position = item.Offset;
        long remaining = item.Length;
        byte[] b = new byte[65536];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        while (remaining > 0)
        {
            int n = f.Read(b, 0, (int)Math.Min(b.Length, remaining));
            if (n == 0)
                throw new EndOfStreamException();
            hash.AppendData(b, 0, n);
            remaining -= n;
        }
        CheckPath(item.Path);
        info = new FileInfo(item.Path);
        if (info.Length != size || info.LastWriteTimeUtc != time)
            throw new InvalidDataException("Package changed");
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    private static uint U(byte[] b, int p) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p, 4));
    private static byte[] Read(FileStream f, long offset, int size)
    {
        if (offset < 0 || size < 0 || offset > f.Length || size > f.Length - offset)
            throw new InvalidDataException("Invalid read extent");
        var b = new byte[size];
        f.Position = offset;
        f.ReadExactly(b);
        return b;
    }
    private static void CheckPath(string path)
    {
        string full = Path.GetFullPath(path), root = Path.GetPathRoot(full)!, current = root;
        foreach (var part in full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked source forbidden");
        }
    }
}
