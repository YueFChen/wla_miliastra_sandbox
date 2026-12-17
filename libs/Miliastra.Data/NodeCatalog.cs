using System.Text;
using System.Text.Json;

namespace Miliastra.Data;

// The numeric fields retain their wire representation: their meanings are not all established.
public sealed record NodeField(int Number, int Wire, string Value);
public sealed record NodePin(int Number, IReadOnlyList<NodeField> Fields, string? Name, ulong? Kind, ulong? Index, string? Direction, ulong? TypeCode, string? TypeName, bool Complete);
public sealed record NodeDefinition(string Id, string? Name, IReadOnlyList<long> GraphFamilies,
    IReadOnlyList<NodeField> Fields, IReadOnlyList<NodePin> Pins, IReadOnlyList<string>? NativeKeys, bool GraphFamiliesComplete = false);

public sealed class NodeCatalog
{
    private readonly Dictionary<string, NodeDefinition> nodes;
    public IReadOnlyList<NodeDefinition> Nodes
    {
        get;
    }
    private NodeCatalog(IEnumerable<NodeDefinition> items)
    {
        Nodes = items.OrderBy(n => n.Id, StringComparer.Ordinal).ToArray();
        nodes = Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
    }
    public NodeDefinition? Find(string id) => nodes.GetValueOrDefault(id);
    public static NodeCatalog Parse(byte[] json)
    {
        using var doc = JsonDocument.Parse(json);
        var result = new List<NodeDefinition>();
        foreach (var item in doc.RootElement.EnumerateObject())
        {
            var obj = item.Value;
            var fields = obj.GetProperty("fields").EnumerateArray().Select(f => new NodeField(f[0].GetInt32(), f[1].GetInt32(), f[2].ToString())).ToArray();
            string? name = obj.TryGetProperty("text", out var texts) ? texts.EnumerateArray().Where(t => t[0].GetInt32() == 206).Select(t => t[2].GetString()).FirstOrDefault() : null;
            var families = obj.TryGetProperty("families", out var fam) ? fam.EnumerateArray().Select(x => x.GetInt64()).Order().ToArray() : fields.Where(f => f.Number == 2 && f.Wire == 0).Select(f => long.Parse(f.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var keys = obj.TryGetProperty("nativeKeys", out var key) ? key.EnumerateArray().Select(x => x.GetString()!).Order(StringComparer.Ordinal).ToArray() : null;
            NodePin[] pins;
            try
            {
                pins = fields.Where(f => f.Number >= 100 && f.Number <= 103 && f.Wire == 2).Select(f => ParsePin(f)).ToArray();
            }
            catch (Exception e) { throw new InvalidDataException($"Node {item.Name}: {e.Message}", e); }
            result.Add(new(item.Name, name, families, fields, pins, keys, obj.TryGetProperty("families", out _)));
        }
        return new(result);
    }
    private static NodePin ParsePin(NodeField pin)
    {
        List<Field> decoded;
        try
        {
            decoded = Proto.Read(Convert.FromHexString(pin.Value));
        }
        catch (InvalidDataException) { return new(pin.Number, new[] { new NodeField(0, 2, pin.Value) }, null, null, null, null, null, null, false); }
        var fields = decoded.Select(f => new NodeField(f.Number, f.Wire, f.Bytes is null ? f.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : Convert.ToHexStringLower(f.Bytes))).ToArray();
        string? name = null;
        var field = fields.FirstOrDefault(f => f.Number == 10 && f.Wire == 2);
        if (field is not null)
        {
            try
            {
                name = Proto.Text(Proto.Read(Convert.FromHexString(field.Value)), 1);
            }
            catch (Exception ex) when (ex is InvalidDataException or DecoderFallbackException) { }
        }
        ulong? kind = null, index = null, code = null;
        string? direction = null, typeName = null;
        bool complete = false;
        try
        {
            var key = Proto.Bodies(decoded, 3).SingleOrDefault();
            if (key is not null)
            {
                var k = Proto.Read(key);
                kind = Proto.Number(k, 1);
                index = Proto.Number(k, 2);
                direction = kind switch
                {
                    1 => "executionInput",
                    2 => "executionOutput",
                    3 => "dataInput",
                    4 => "dataOutput",
                    _ => null
                };
                complete = direction is not null && pin.Number == (int)kind + 99;
            }
            var type = Proto.Bodies(decoded, 4).SingleOrDefault();
            if (type is not null && type.Length > 0)
            {
                var t = Proto.Read(type);
                var c = Proto.Number(t, 4);
                if (c != 0)
                    code = c;
            }
            typeName = code switch
            {
                1 => "entity",
                2 => "guid",
                3 => "int",
                4 => "bool",
                5 => "float",
                6 => "string",
                7 => "guidList",
                8 => "intList",
                9 => "boolList",
                10 => "floatList",
                11 => "stringList",
                12 => "vector3",
                13 => "entityList",
                15 => "vector3List",
                20 => "config",
                21 => "prefab",
                22 => "configList",
                23 => "prefabList",
                _ => null
            };
        }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException) { complete = false; }
        return new(pin.Number, fields, name, kind, index, direction, code, typeName, complete);
    }
}

public sealed record NodeChange(string Id, string Kind, IReadOnlyList<string> Categories, NodeDefinition? Before, NodeDefinition? After);
public sealed record NodeDiffResult(IReadOnlyList<NodeChange> Changes, int Added, int Removed, int Changed, int ComparableChanges, int MetadataOnlyChanges, int IncompleteComparisons, int CoverageOnlyChanges, int TruncatedPins);
public static class NodeDiff
{
    public static NodeDiffResult Compare(NodeCatalog before, NodeCatalog after)
    {
        var changes = new List<NodeChange>();
        foreach (var id in before.Nodes.Select(n => n.Id).Union(after.Nodes.Select(n => n.Id)).Order(StringComparer.Ordinal))
        {
            var a = before.Find(id);
            var b = after.Find(id);
            if (a is null || b is null)
            {
                changes.Add(new(id, a is null ? "added" : "removed", Array.Empty<string>(), a, b));
                continue;
            }
            var categories = new List<string>();
            if (!a.GraphFamilies.SequenceEqual(b.GraphFamilies))
                categories.Add(a.GraphFamiliesComplete && b.GraphFamiliesComplete ? "graphFamily" : "graphFamilyUnverified");
            if (a.Name is not null && b.Name is not null && a.Name != b.Name)
                categories.Add("name");
            // Pin wire fields except optional native name are compared as opaque encoded parameters.
            if (!PinCore(a).SequenceEqual(PinCore(b)))
                categories.Add("pinEncoding");
            if (a.Pins.All(p => p.Complete) && b.Pins.All(p => p.Complete) && a.Pins.Select(p => (p.Kind, p.Index)).Distinct().Count() == a.Pins.Count && b.Pins.Select(p => (p.Kind, p.Index)).Distinct().Count() == b.Pins.Count)
            {
                var ap = a.Pins.ToDictionary(p => (p.Kind, p.Index));
                var bp = b.Pins.ToDictionary(p => (p.Kind, p.Index));
                if (bp.Keys.Except(ap.Keys).Any())
                    categories.Add("pinAdded");
                if (ap.Keys.Except(bp.Keys).Any())
                    categories.Add("pinRemoved");
                if (ap.Keys.Intersect(bp.Keys).Any(k => ap[k].TypeCode is not null && bp[k].TypeCode is not null && ap[k].TypeCode != bp[k].TypeCode))
                    categories.Add("pinType");
            }
            else if (!PinCore(a).SequenceEqual(PinCore(b)))
                categories.Add("pinIncomplete");
            if (!Other(a).SequenceEqual(Other(b)))
                categories.Add("unclassifiedFields");
            if ((a.Pins.All(p => p.Name is not null) && b.Pins.All(p => p.Name is not null) && !PinNames(a).SequenceEqual(PinNames(b))) || (a.NativeKeys is not null && b.NativeKeys is not null && !a.NativeKeys.SequenceEqual(b.NativeKeys)))
                categories.Add("metadata");
            if ((a.NativeKeys is null) != (b.NativeKeys is null) || a.GraphFamiliesComplete != b.GraphFamiliesComplete || (a.Name is null) != (b.Name is null) || a.Pins.Any(p => p.Name is null) != b.Pins.Any(p => p.Name is null) || categories.Contains("pinIncomplete") || (categories.Count > 0 && (HasTruncated(a) || HasTruncated(b))))
                categories.Add("incomplete");
            if (categories.Count > 0)
                changes.Add(new(id, "changed", categories, a, b));
        }
        var changed = changes.Where(c => c.Kind == "changed").ToArray();
        return new(changes, changes.Count(c => c.Kind == "added"), changes.Count(c => c.Kind == "removed"), changed.Length,
            changed.Count(c => c.Categories.Any(x => x is "name" or "graphFamily" or "pinAdded" or "pinRemoved" or "pinType")), changed.Count(c => c.Categories.Contains("metadata") && c.Categories.All(x => x is "metadata" or "incomplete")), changed.Count(c => c.Categories.Contains("incomplete")), changed.Count(c => c.Categories.All(x => x == "incomplete")), changes.Count(c => c.Kind == "changed" && (HasTruncated(c.Before!) || HasTruncated(c.After!))));
    }
    private static bool HasTruncated(NodeDefinition n) => n.Pins.Any(p => p.Fields.Any(f => f.Number == 0));
    private static IEnumerable<string> PinCore(NodeDefinition n) => n.Pins.SelectMany(p => p.Fields.Where(f => f.Number != 10).Select(f => $"{p.Number}:{f.Number}:{f.Wire}:{f.Value}"));
    private static IEnumerable<string> PinNames(NodeDefinition n) => n.Pins.Where(p => p.Name is not null).Select(p => $"{p.Number}:{p.Name}");
    private static IEnumerable<string> Other(NodeDefinition n) => n.Fields.Where(f => !(f.Number >= 100 && f.Number <= 103) && !(f.Number == 2 && f.Wire == 2) && f.Number != 209).Select(f => $"{f.Number}:{f.Wire}:{f.Value}");
}
