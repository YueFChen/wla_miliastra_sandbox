using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

// Copy whole wire fields when changing a GIL; fixed-width and unknown fields survive.
internal static class Wire
{
    internal static byte[] UInt(int field, ulong value)
    {
        using var s = new MemoryStream();
        Proto.UInt(s, field, value);
        return s.ToArray();
    }
    internal static byte[] Blob(int field, byte[] value)
    {
        using var s = new MemoryStream();
        Proto.Blob(s, field, value);
        return s.ToArray();
    }
    internal static byte[] Join(params byte[][] pieces) => pieces.SelectMany(x => x).ToArray();
    internal static byte[] One(byte[] msg, int field) => Proto.Records(msg, field).Single();
    internal static ulong Num(byte[] msg, int field) => Proto.Fields(msg).SingleOrDefault(x => x.Field == field && x.Body == null).Number;
    internal static string Text(byte[] msg, int field) => new UTF8Encoding(false, true).GetString(One(msg, field));

    private static IEnumerable<(int Field, int Start, int Payload, int End)> Layout(byte[] msg)
    {
        for (int i = 0; i < msg.Length;)
        {
            int start = i;
            ulong tag = Proto.ReadUInt(msg, ref i);
            int payload = i;
            switch (tag & 7)
            {
                case 0:
                    Proto.ReadUInt(msg, ref i);
                    break;
                case 1:
                    i = checked(i + 8);
                    break;
                case 5:
                    i = checked(i + 4);
                    break;
                case 2:
                    int n = checked((int)Proto.ReadUInt(msg, ref i));
                    payload = i;
                    i = checked(i + n);
                    break;
                default:
                    throw new InvalidDataException("Unsupported field type");
            }
            if (i > msg.Length || tag < 8)
                throw new InvalidDataException("Invalid field");
            yield return (checked((int)(tag >> 3)), start, payload, i);
        }
    }

    internal static IEnumerable<(int Field, byte[] Bytes)> Raw(byte[] msg) =>
        Layout(msg).Select(v => (v.Field, msg[v.Start..v.End]));

    internal static byte[] MergeFields(byte[] stored, byte[] previous, byte[] incoming, int except = 0)
    {
        var before = Raw(previous).ToLookup(v => v.Field, v => v.Bytes);
        var after = Raw(incoming).ToLookup(v => v.Field, v => v.Bytes);
        byte[] Concat(IEnumerable<byte[]> parts) => parts.SelectMany(p => p).ToArray();
        var changed = before.Select(g => g.Key).Union(after.Select(g => g.Key)).Where(f =>
            f != except && !Concat(before[f]).AsSpan().SequenceEqual(Concat(after[f]))).ToHashSet();
        using var output = new MemoryStream();
        var written = new HashSet<int>();
        foreach (var (field, bytes) in Raw(stored))
        {
            if (!changed.Contains(field))
                output.Write(bytes);
            else if (written.Add(field))
                output.Write(Concat(after[field]));
        }
        foreach (int field in changed.Where(f => !written.Contains(f)))
            output.Write(Concat(after[field]));
        return output.ToArray();
    }

    internal static byte[] Edit(byte[] msg, int field, Func<byte[], byte[]?> transform, byte[]? append = null)
    {
        using var s = new MemoryStream();
        foreach (var item in Layout(msg))
        {
            if (item.Field != field)
                s.Write(msg, item.Start, item.End - item.Start);
            else if (transform(msg[item.Payload..item.End]) is byte[] replacement)
                Proto.Blob(s, field, replacement);
        }
        if (append != null)
            Proto.Blob(s, field, append);
        return s.ToArray();
    }
}
