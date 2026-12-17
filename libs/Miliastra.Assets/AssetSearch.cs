using System.Text.Json;
using Miliastra.Data;

namespace Miliastra.Assets;

// Local media paths remain in the adapter and never appear in search results.
public sealed record Preview(string ResourceType, string Id, string LocalPath);
public sealed record AssetSearchItem(
    string Type, string Id, string? Name, string? Category, double? DurationSeconds,
    string? Reference, string[]? OriginalTags, string[]? ExtendedTags,
    string Source, bool LocalOnly, string? LocalName, string? LocalCategory,
    string[]? LocalTags, bool HasPreview);
public sealed record AssetSearchWarning(string Type, string Message);
public sealed record AssetSearchResult(IReadOnlyList<AssetSearchItem> Items, IReadOnlyList<AssetSearchWarning> Warnings);

public sealed class AssetSearch(DataPack pack)
{
    public IReadOnlyList<ResourceRecord> Search(string? type = null, string? query = null, int limit = 50) =>
        pack.Search(type, query, limit);

    public AssetSearchResult SearchCatalog(string? type, string? query, int limit, IReadOnlyDictionary<string, string> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        if (limit is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(limit));
        string? requested = string.IsNullOrWhiteSpace(type) ? null : type.Trim();
        var warnings = new List<AssetSearchWarning>();
        var local = new Dictionary<(string Type, string Id), LocalAsset>();
        foreach (string kind in new[] { "sfx", "music", "image", "ui_effect" })
        {
            if (requested is not null && !requested.Equals(kind, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!roots.TryGetValue(kind, out var root) || string.IsNullOrWhiteSpace(root))
                continue;
            try
            {
                foreach (var item in LocalCatalog.Load(kind, root))
                    local.Add((kind, item.Resource.Id), item);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or
                ArgumentException or InvalidOperationException or KeyNotFoundException or NotSupportedException or FormatException)
            {
                // Discard a partially read catalog so corruption cannot affect authoritative data.
                foreach (var key in local.Keys.Where(k => k.Type == kind).ToArray())
                    local.Remove(key);
                warnings.Add(new(kind, "本地目录不可读取或格式无效；已保留版本数据。"));
            }
        }

        // Search() enforces the active pack's existing type semantics. Records beyond its 1000-item
        // page are also considered so a blank or enriched query does not hide later resources.
        var native = pack.Search(requested, null, 1000).ToList();
        var seen = native.Select(x => (x.Type, x.Id)).ToHashSet();
        native.AddRange(pack.Records.Where(x => (requested is null || x.Type.Equals(requested, StringComparison.OrdinalIgnoreCase)) && seen.Add((x.Type, x.Id))));
        var rows = new List<AssetSearchItem>();
        foreach (var item in native)
        {
            LocalAsset? supplement = null;
            // Image and icon IDs occupy different domains. Only exact same-type audio IDs merge.
            if (item.Type is "sfx" or "music")
                local.Remove((item.Type, item.Id), out supplement);
            var row = new AssetSearchItem(item.Type, item.Id, item.Name, item.Category, item.DurationSeconds,
                item.Reference, item.OriginalTags, item.ExtendedTags, "Native", false,
                supplement?.Resource.Name, supplement?.Resource.Category, supplement?.Resource.ExtendedTags,
                !string.IsNullOrEmpty(supplement?.PreviewPath));
            if (Matches(row, query))
                rows.Add(row);
        }
        foreach (var item in local.Values)
        {
            var resource = item.Resource;
            var row = new AssetSearchItem(resource.Type, resource.Id, resource.Name, resource.Category, resource.DurationSeconds,
                null, null, null, "Local", true, resource.Name, resource.Category, resource.ExtendedTags,
                !string.IsNullOrEmpty(item.PreviewPath));
            if (Matches(row, query))
                rows.Add(row);
        }
        return new(rows.OrderBy(x => Rank(x, query)).ThenBy(x => x.Type, StringComparer.Ordinal).ThenBy(x => x.Id, StringComparer.Ordinal).Take(limit).ToArray(), warnings);
    }

    private static int Rank(AssetSearchItem item, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return 0;
        bool Eq(string? value) => string.Equals(value, query, StringComparison.OrdinalIgnoreCase);
        if (Eq(item.Id))
            return 0;
        if (Eq(item.Name) || Eq(item.LocalName))
            return 1;
        if (Eq(item.Category) || Eq(item.LocalCategory))
            return 2;
        if ((item.OriginalTags?.Any(Eq) ?? false) || (item.ExtendedTags?.Any(Eq) ?? false) || (item.LocalTags?.Any(Eq) ?? false))
            return 3;
        return 4;
    }
    private static bool Matches(AssetSearchItem item, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;
        bool Contains(string? value) => value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
        return Contains(item.Id) || Contains(item.Name) || Contains(item.Category) || Contains(item.LocalName) ||
            Contains(item.LocalCategory) || (item.OriginalTags?.Any(Contains) ?? false) ||
            (item.ExtendedTags?.Any(Contains) ?? false) || (item.LocalTags?.Any(Contains) ?? false);
    }
}
