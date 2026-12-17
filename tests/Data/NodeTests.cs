using System.Text;
using Miliastra.Data;
static class NodeTests
{
    public static void Check(DataPack old, DataPack current)
    {
        var a = NodeCatalog.Parse(old.Files["node_defs.json"]);
        var b = NodeCatalog.Parse(current.Files["node_defs.json"]);
        if (a.Find("1")?.Name is null || b.Find("1")?.Pins.Count == 0 || b.Find("4561") is null || b.Find("1")!.Pins.First().Direction != "executionInput" || b.Find("1")!.Pins.First(p => p.Kind == 3).TypeName != "string")
            throw new Exception("Node lookup");
        foreach (var (pack, catalog) in new[] { (old, a), (current, b) })
            foreach (var node in catalog.Nodes)
                if (pack.Records.Single(r => r.Type == "node_definition" && r.Id == node.Id).Name != node.Name)
                    throw new Exception("Node index name mismatch");
        if (NodeDiff.Compare(a, a).Changes.Count != 0)
            throw new Exception("Self diff");
        var diff = NodeDiff.Compare(a, b);
        if (diff.Added != 89 || diff.Removed != 1 || diff.IncompleteComparisons != 743 || diff.Changes.Count(c => c.Categories.Contains("name")) != 2 || diff.CoverageOnlyChanges == 0 || diff.TruncatedPins == 0)
            throw new Exception("Node baseline");
        var first = System.Text.Json.JsonSerializer.Serialize(diff);
        var second = System.Text.Json.JsonSerializer.Serialize(NodeDiff.Compare(a, b));
        if (first != second)
            throw new Exception("Diff ordering");
        static NodeCatalog Parse(string value) => NodeCatalog.Parse(Encoding.UTF8.GetBytes(value));
        var x = Parse("{\"1\":{\"fields\":[[1,0,1],[900,0,1]]}}");
        var y = Parse("{\"1\":{\"fields\":[[1,0,1],[900,0,2]]}}");
        var p1 = Parse("{\"1\":{\"fields\":[[102,2,\"1a02080322022003\"]]}}");
        var p2 = Parse("{\"1\":{\"fields\":[[102,2,\"1a02080322022006\"]]}}");
        var empty = Parse("{\"1\":{\"fields\":[]}}");
        if (!NodeDiff.Compare(empty, p1).Changes.Single().Categories.Contains("pinAdded") || !NodeDiff.Compare(p1, empty).Changes.Single().Categories.Contains("pinRemoved"))
            throw new Exception("Pin add/remove");
        var truncated = Parse("{\"1\":{\"fields\":[[102,2,\"1a02ff\"]]}}");
        var truncatedDiff = NodeDiff.Compare(truncated, p1);
        if (truncatedDiff.TruncatedPins != 1 || truncatedDiff.Changes.Single().Categories.Contains("pinRemoved") || truncatedDiff.Changes.Single().Categories.Contains("pinType"))
            throw new Exception("Truncated pin comparison");
        var familyA = Parse("{\"1\":{\"fields\":[],\"families\":[1]}}");
        var familyB = Parse("{\"1\":{\"fields\":[],\"families\":[2]}}");
        if (NodeDiff.Compare(familyA, familyB).ComparableChanges != 1)
            throw new Exception("Complete family comparison");
        var coverage = Parse("{\"1\":{\"fields\":[],\"families\":[],\"nativeKeys\":[]}}");
        var coverageDiff = NodeDiff.Compare(empty, coverage);
        if (coverageDiff.CoverageOnlyChanges != 1 || coverageDiff.MetadataOnlyChanges != 0)
            throw new Exception("Coverage statistics");
        if (DataDiff.Compare(current, current).Changed.Count != 0)
            throw new Exception("Resource self diff");
        if (!NodeDiff.Compare(p1, p2).Changes.Single().Categories.Contains("pinType"))
            throw new Exception("Pin type diff");
        if (!NodeDiff.Compare(x, y).Changes.Single().Categories.Contains("unclassifiedFields"))
            throw new Exception("Unknown field ignored");
    }
}
