using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Miliastra.Data;

internal static class EditorNodeReader
{
    private const string NodeDir = "Resource/Json/Beyond/Node/";
    private const string TextDir = "Resource/Json/TextMap/CHS/";
    private static Field One(List<Field> rows, int number, int wire) => rows.Single(f => f.Number == number && f.Wire == wire);
    private static IEnumerable<KeyValuePair<string, byte[]>> InDirectory(Dictionary<string, byte[]> files, string prefix) =>
        files.Where(x => x.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Key, StringComparer.Ordinal);

    public static byte[] Read(Dictionary<string, byte[]> files)
    {
        var texts = ReadTexts(files);
        var result = new SortedDictionary<ulong, object>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in InDirectory(files, NodeDir))
        {
            var (id, value) = ReadNode(file.Value, texts, seen);
            if (!result.TryAdd(id, value))
                throw new InvalidDataException("Duplicate node ID");
        }
        var serial = result.ToDictionary(x => x.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), x => x.Value);
        return JsonSerializer.SerializeToUtf8Bytes(serial, new JsonSerializerOptions
        {
            WriteIndented = true,
            NewLine = "\n",
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    private static Dictionary<ulong, string> ReadTexts(Dictionary<string, byte[]> files)
    {
        var texts = new Dictionary<ulong, string>();
        var utf8 = new UTF8Encoding(false, true);
        foreach (var file in InDirectory(files, TextDir))
            foreach (var body in Proto.Bodies(Proto.Read(file.Value), 2))
            {
                var row = Proto.Read(body);
                var hash = One(row, 2, 0).Value;
                var bytes = row.Where(x => x.Number == 3 && x.Wire == 2).Select(x => x.Bytes!).SingleOrDefault() ?? [];
                var text = utf8.GetString(bytes);
                if (texts.TryGetValue(hash, out var previous) && previous != text)
                    throw new InvalidDataException("Conflicting text hash");
                texts[hash] = text;
            }
        return texts;
    }

    private static (ulong Id, object Value) ReadNode(byte[] bytes, Dictionary<ulong, string> texts, HashSet<string> seen)
    {
        var body = Proto.Read(bytes);
        var keys = Proto.Bodies(body, 4).Select(x => One(Proto.Read(x), 1, 2).Bytes!).ToArray();
        if (keys.Length == 0)
            throw new InvalidDataException("Missing native key");
        var keyFields = Proto.Read(keys[0]);
        var id = One(keyFields, 5, 0).Value;
        var families = new List<ulong>();
        var nativeKeys = new List<string>();
        foreach (var key in keys)
        {
            var row = Proto.Read(key);
            if (One(row, 5, 0).Value != id)
                throw new InvalidDataException("Inconsistent native key");
            var hex = Convert.ToHexStringLower(key);
            if (!seen.Add(hex))
                throw new InvalidDataException("Duplicate native key");
            nativeKeys.Add(hex);
            var family = One(row, 2, 0).Value;
            if (!families.Contains(family))
                families.Add(family);
        }
        var all = keyFields.Concat(body.Where(x => x.Number != 4 || x.Wire != 2)).ToArray();
        var hashes = all.Where(x => (x.Number == 206 || x.Number == 207) && x.Wire == 0).ToArray();
        var value = new Dictionary<string, object>
        {
            ["fields"] = all.Select(x => new object[] { x.Number, x.Wire, x.Bytes is null ? x.Value : Convert.ToHexStringLower(x.Bytes) }).ToArray(),
            ["hashes"] = hashes.Select(x => new object[] { x.Number, x.Value }).ToArray(),
            ["text"] = hashes.Where(x => texts.TryGetValue(x.Value, out var t) && t.Length != 0)
                .Select(x => new object[] { x.Number, x.Value, texts[x.Value] }).ToArray(),
            ["families"] = families,
            ["nativeKeys"] = nativeKeys
        };
        return (id, value);
    }
}
