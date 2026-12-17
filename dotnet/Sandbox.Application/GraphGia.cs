using System.Buffers.Binary;
using System.Text;

namespace Sandbox.Application;

// Reconstructs the transitive GIA document closure from a saved GIL and a WPF graph record.
public static class GraphGia
{
    readonly record struct Key(ulong Kind, ulong Subtype, ulong Id) : IComparable<Key>
    {
        public int CompareTo(Key x)
        {
            int c = Kind.CompareTo(x.Kind);
            if (c == 0)
                c = Subtype.CompareTo(x.Subtype);
            return c == 0 ? Id.CompareTo(x.Id) : c;
        }
    }
    static readonly Dictionary<ulong, (ulong Kind, ulong Subtype, ulong Category)> Families = new()
    {
        [20000] = (5, 0, 9),
        [20001] = (1, 3, 10),
        [20002] = (1, 3, 11),
        [20003] = (5, 0, 22),
        [20004] = (5, 0, 23),
        [20005] = (5, 0, 46),
        [20007] = (1, 3, 51),
        [20008] = (1, 3, 52),
        [20009] = (1, 3, 53)
    };
    static Key GraphKey(byte[] header)
    {
        ulong family = Wire.Num(header, 2);
        if (!Families.TryGetValue(family, out var f))
            throw new BridgeException("UNSUPPORTED_GRAPH", "未知图族 " + family);
        return new(f.Kind, f.Subtype, Wire.Num(header, 5));
    }
    static byte[] AssetKey(Key k) => Wire.Join(Wire.Number(2, k.Kind), k.Subtype == 0 ? [] : Wire.Number(3, k.Subtype), Wire.Number(4, k.Id));
    static IEnumerable<ulong> References(byte[] record, params int[] path)
    {
        IEnumerable<byte[]> rows = [record];
        foreach (int field in path[..^1])
            rows = rows.SelectMany(r => Wire.Values(r, field)).ToArray();
        return rows.SelectMany(r => Wire.Fields(r).Where(f => f.Number == path[^1] && f.Type == 0 && f.Value != 0).Select(f => f.Value));
    }
    static void Add(Dictionary<Key, List<Key>> index, Key key, Key value)
    {
        if (!index.TryGetValue(key, out var list))
            index[key] = list = [];
        list.Add(value);
    }
    public static byte[] Export(byte[] gil, byte[] graph, string filename)
    {
        if (gil.Length < 24 || BinaryPrimitives.ReadUInt32BigEndian(gil.AsSpan(16, 4)) != gil.Length - 24)
            throw new BridgeException("INVALID_GIL", "关卡容器长度无效");
        byte[] root = gil[20..^4], section = Wire.One(root, 10);
        var graphRows = new Dictionary<Key, byte[]>();
        var defs = new Dictionary<Key, byte[]>();
        var templates = new Dictionary<Key, byte[]>();
        var compound = new Dictionary<Key, Key>();
        var structs = new Dictionary<Key, List<Key>>();
        var signals = new Dictionary<string, List<Key>>();
        foreach (int tag in new[] { 1, 4 })
        foreach (byte[] row in Wire.Values(section, tag))
        {
            byte[] hdr = Wire.One(Wire.One(row, 1), 1);
            if (Families.ContainsKey(Wire.Num(hdr, 2)))
                graphRows.Add(GraphKey(hdr), row);
        }
        foreach (byte[] row in Wire.Values(section, 2))
        {
            byte[] node = Wire.One(row, 1), head = Wire.One(node, 4), meta = Wire.One(node, 107);
            var key = new Key(23, 0, Wire.Num(Wire.One(head, 1), 5));
            defs.Add(key, row);
            ulong op = Wire.Num(meta, 1);
            if (op == 1000)
            foreach (byte[] impl in Wire.Values(head, 4))
                compound[GraphKey(impl)] = key;
            if (op is 1003 or 1004 or 1005)
                Add(structs, new Key(1, 15, Wire.Num(Wire.One(meta, op == 1003 ? 104 : op == 1004 ? 105 : 106), 1)), key);
            if (op is 1001 or 1002 or 1006)
            {
                string name = Convert.ToBase64String(Wire.One(Wire.One(meta, op == 1001 ? 101 : op == 1002 ? 102 : 108), 1));
                if (!signals.TryGetValue(name, out var list))
                    signals[name] = list = [];
                list.Add(key);
            }
        }
        foreach (byte[] row in Wire.Values(section, 6))
        foreach (byte[] v in Wire.Values(row, 1))
            templates.Add(new Key(1, 15, Wire.Num(v, 1)), row);
        Key main = GraphKey(Wire.One(graph, 1));
        graphRows[main] = Wire.Message(1, graph);
        var pending = new Stack<Key>();
        pending.Push(main);
        var docs = new Dictionary<Key, byte[]>();
        while (pending.Count > 0)
        {
            Key key = pending.Pop();
            if (docs.ContainsKey(key))
                continue;
            var refs = new HashSet<Key>();
            byte[] name = [];
            byte[] row;
            int tag;
            ulong category;
            if (graphRows.TryGetValue(key, out row!))
            {
                byte[] g = Wire.One(row, 1), hdr = Wire.One(g, 1);
                tag = 13;
                category = Families[Wire.Num(hdr, 2)].Category;
                name = Wire.One(g, 2);
                if (compound.TryGetValue(key, out var comp))
                    refs.Add(comp);
                foreach (byte[] n in Wire.Values(g, 3))
                {
                    foreach (ulong id in References(n, 10, 100, 1))
                        refs.Add(new(1, 15, id));
                    foreach (int slot in new[] { 2, 3 })
                    foreach (byte[] h in Wire.Values(n, slot))
                    if (Wire.Num(h, 3) == 22001)
                        refs.Add(new(23, 0, Wire.Num(h, 5)));
                    foreach (byte[] pin in Wire.Values(n, 4))
                    {
                        if (Wire.Num(pin, 4) == 18)
                        foreach (ulong id in References(pin, 3, 101, 1))
                        {
                            var k = new Key(1, 3, id);
                            if (graphRows.ContainsKey(k))
                                refs.Add(k);
                        }
                        if (Wire.Num(pin, 4) == 26)
                        foreach (var path in new[] { new[] { 3, 110, 2, 4, 100, 100, 1 }, new[] { 3, 110, 5, 100, 1, 101, 1 } })
                        foreach (ulong id in References(pin, path))
                            refs.Add(new(1, 15, id));
                    }
                }
                foreach (byte[] v in Wire.Values(g, 7))
                {
                    foreach (ulong id in References(v, 1, 100, 1))
                        refs.Add(new(1, 15, id));
                    foreach (int slot in new[] { 100, 101, 102, 103, 106 })
                    foreach (ulong id in References(v, 3, slot, 4, 102, 1, 104, 2))
                        refs.Add(new(1, 15, id));
                }
            }
            else if (defs.TryGetValue(key, out row!))
            {
                byte[] n = Wire.One(row, 1), head = Wire.One(n, 4), meta = Wire.One(n, 107);
                ulong op = Wire.Num(meta, 1);
                tag = 14;
                category = op == 1001 ? 14UL : 12UL;
                foreach (byte[] h in Wire.Values(head, 2))
                if (Wire.Num(h, 3) == 22001)
                    refs.Add(new(23, 0, Wire.Num(h, 5)));
                if (op == 1000)
                foreach (byte[] h in Wire.Values(head, 4))
                    refs.Add(GraphKey(h));
                if (op is 1001 or 1002 or 1006)
                {
                    string signal = Convert.ToBase64String(Wire.One(Wire.One(meta, op == 1001 ? 101 : op == 1002 ? 102 : 108), 1));
                    if (!signals.TryGetValue(signal, out var values))
                        throw new BridgeException("MISSING_DEPENDENCY", "缺少信号定义");
                    foreach (var k in values)
                        refs.Add(k);
                }
                if (op is 1003 or 1004 or 1005)
                    refs.Add(new(1, 15, Wire.Num(Wire.One(meta, op == 1003 ? 104 : op == 1004 ? 105 : 106), 1)));
                foreach (int slot in new[] { 100, 101, 102, 103, 106 })
                foreach (byte[] pin in Wire.Values(n, slot))
                foreach (byte[] typ in Wire.Values(pin, 4))
                foreach (byte[] r in Wire.Values(typ, 104))
                    refs.Add(new(1, 15, Wire.Num(r, 2)));
                name = Wire.One(n, 200);
            }
            else if (templates.TryGetValue(key, out row!))
            {
                tag = 22;
                category = Wire.Num(Wire.One(row, 1), 2) switch
                {
                    0 => 29UL,
                    2 => 33UL,
                    _ => throw new BridgeException("UNSUPPORTED_DEPENDENCY", "不支持的结构体类型")
                };
                if (structs.TryGetValue(key, out var values))
                foreach (Key k in values)
                    refs.Add(k);
            }
            else
                throw new BridgeException("MISSING_DEPENDENCY", $"关卡缺少依赖资源 {key}");
            refs.Remove(key);
            using var doc = new MemoryStream();
            doc.Write(Wire.Message(1, AssetKey(key)));
            foreach (Key dep in refs.Order())
                doc.Write(Wire.Message(2, AssetKey(dep)));
            if (name.Length > 0)
                doc.Write(Wire.Message(3, name));
            doc.Write(Wire.Number(5, category));
            doc.Write(Wire.Message(tag, Wire.Message(1, row)));
            docs.Add(key, doc.ToArray());
            foreach (Key dep in refs.OrderDescending())
                pending.Push(dep);
        }
        using var body = new MemoryStream();
        foreach (var (key, doc) in docs)
            body.Write(Wire.Message(key == main ? 1 : 2, doc));
        ulong owner = Wire.Num(root, 39), level = Wire.Num(root, 1);
        byte[] stamp = Encoding.UTF8.GetBytes($"{owner}-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}-{level}-\\{filename}");
        body.Write(Wire.Message(3, stamp));
        byte[] version = Wire.One(root, 43);
        body.Write(Wire.Message(5, version.Length == 0 ? "7.3.0"u8.ToArray() : version));
        byte[] content = body.ToArray(), output = new byte[24 + content.Length];
        int[] header = [content.Length + 20, 1, 806, 3, content.Length];
        for (int i = 0; i < header.Length; i++)
            BinaryPrimitives.WriteInt32BigEndian(output.AsSpan(i * 4, 4), header[i]);
        content.CopyTo(output, 20);
        BinaryPrimitives.WriteInt32BigEndian(output.AsSpan(20 + content.Length, 4), 1657);
        return output;
    }
}
