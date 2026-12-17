using System.Buffers.Binary;
using System.Text;

// Small wire reader. Resource records are copied verbatim so unknown fields survive.
internal static class Proto
{
    internal static ulong ReadUInt(byte[] bytes, ref int offset)
    {
        ulong result = 0;
        for (int shift = 0; shift <= 63 && offset < bytes.Length; shift += 7)
        {
            byte value = bytes[offset++];
            if (shift == 63 && value > 1)
                throw new InvalidDataException("Varint overflow");
            result |= (ulong)(value & 127) << shift;
            if (value < 128)
                return result;
        }
        throw new InvalidDataException("Invalid varint");
    }

    internal readonly record struct WireField(int Number, ulong Value, byte[]? Bytes, int Type);
    internal static IEnumerable<WireField> WireFields(byte[] bytes)
    {
        int offset = 0;
        while (offset < bytes.Length)
        {
            ulong tag = ReadUInt(bytes, ref offset);
            int field = checked((int)(tag >> 3));
            if (field == 0)
                throw new InvalidDataException("Field zero");
            int wire = (int)(tag & 7);
            if (wire == 0)
            {
                yield return new(field, ReadUInt(bytes, ref offset), null, wire);
                continue;
            }
            int length = wire switch
            {
                2 => checked((int)ReadUInt(bytes, ref offset)),
                1 => 8,
                5 => 4,
                _ => throw new InvalidDataException("Unsupported wire type")
            };
            if (length < 0 || length > bytes.Length - offset)
                throw new InvalidDataException("Incomplete field");
            byte[] value = bytes.AsSpan(offset, length).ToArray();
            offset += length;
            yield return new(field, 0, value, wire);
        }
    }
    internal static IEnumerable<(int Field, ulong Number, byte[]? Body)> Fields(byte[] bytes) =>
        WireFields(bytes).Where(f => f.Type is 0 or 2).Select(f => (f.Number, f.Value, f.Bytes));
    internal static IEnumerable<byte[]> Records(byte[] bytes, int field) =>
        Fields(bytes).Where(f => f.Field == field && f.Body != null).Select(f => f.Body!);
    internal static ulong Number(byte[] bytes, int field) =>
        Fields(bytes).Single(f => f.Field == field && f.Body == null).Number;

    private static void Varint(Stream stream, ulong value)
    {
        while (value >= 128)
        {
            stream.WriteByte((byte)(128 | (value & 127)));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }
    internal static byte[] VarBytes(ulong value)
    {
        using var stream = new MemoryStream();
        Varint(stream, value);
        return stream.ToArray();
    }
    internal static void UInt(Stream stream, int field, ulong value)
    {
        Varint(stream, (ulong)field << 3);
        Varint(stream, value);
    }
    internal static void Blob(Stream stream, int field, byte[] bytes)
    {
        Varint(stream, ((ulong)field << 3) | 2);
        Varint(stream, (ulong)bytes.Length);
        stream.Write(bytes);
    }
    internal static void Text(Stream stream, int field, string text) =>
        Blob(stream, field, Encoding.UTF8.GetBytes(text));
}
