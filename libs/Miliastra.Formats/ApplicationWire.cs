using System.Text;
namespace Sandbox.Application;

// Application reads optional fields permissively; encoding and wire parsing are shared.
internal static class Wire
{
    internal static IEnumerable<global::Proto.WireField> Fields(byte[] data) => global::Proto.WireFields(data);
    internal static byte[] One(byte[] b, int f) => Fields(b).FirstOrDefault(x => x.Number == f && x.Bytes != null).Bytes ?? [];
    internal static ulong Num(byte[] b, int f) => Fields(b).FirstOrDefault(x => x.Number == f && x.Type == 0).Value;
    internal static IEnumerable<byte[]> Values(byte[] b, int f) => Fields(b).Where(x => x.Number == f && x.Bytes != null).Select(x => x.Bytes!);
    internal static string Text(byte[] b, int f) => Encoding.UTF8.GetString(One(b, f));
    internal static byte[] Var(ulong value) => global::Proto.VarBytes(value);
    internal static byte[] Number(int field, ulong value) => global::Wire.UInt(field, value);
    internal static byte[] Message(int field, byte[] value) => global::Wire.Blob(field, value);
    internal static byte[] Join(params byte[][] items) => global::Wire.Join(items);
}
