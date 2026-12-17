namespace Miliastra.Data;

public sealed record ResourceChange(ResourceRecord Before, ResourceRecord After);
public sealed record DataDiffResult(string From, string To, IReadOnlyList<ResourceRecord> Added, IReadOnlyList<ResourceRecord> Removed, IReadOnlyList<ResourceChange> Changed, NodeDiffResult NodeChanges);
public static class DataDiff
{
    public static DataDiffResult Compare(DataPack before, DataPack after)
    {
        var left = before.Records.ToDictionary(r => (r.Type, r.Id));
        var right = after.Records.ToDictionary(r => (r.Type, r.Id));
        var keys = left.Keys.Union(right.Keys).OrderBy(k => k.Type, StringComparer.Ordinal).ThenBy(k => k.Id, StringComparer.Ordinal).ToArray();
        return new(before.Version, after.Version,
            keys.Where(k => !left.ContainsKey(k)).Select(k => right[k]).ToArray(),
            keys.Where(k => !right.ContainsKey(k)).Select(k => left[k]).ToArray(),
            keys.Where(k => left.ContainsKey(k) && right.ContainsKey(k) && !Equal(left[k], right[k])).Select(k => new ResourceChange(left[k], right[k])).ToArray(),
            NodeDiff.Compare(NodeCatalog.Parse(before.Files["node_defs.json"]), NodeCatalog.Parse(after.Files["node_defs.json"])));
    }
    private static bool Equal(ResourceRecord a, ResourceRecord b) =>
        a.Type == b.Type && a.Id == b.Id && a.Name == b.Name && a.Category == b.Category &&
        a.DurationSeconds == b.DurationSeconds && a.Reference == b.Reference &&
        EqualTags(a.OriginalTags, b.OriginalTags) && EqualTags(a.ExtendedTags, b.ExtendedTags);
    private static bool EqualTags(string[]? a, string[]? b) =>
        a is null ? b is null : b is not null && a.SequenceEqual(b, StringComparer.Ordinal);
}
