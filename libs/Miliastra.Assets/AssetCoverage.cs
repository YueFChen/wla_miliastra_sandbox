using System.Text.Json;
using Miliastra.Data;

namespace Miliastra.Assets;

public sealed record AssetSourceConfigResult(Dictionary<string, string> Roots, List<string> Warnings);
public static class AssetSourceConfig
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct FileInfoNative
    {
        public uint Attributes; public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write; public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle, out FileInfoNative info);
    private static void RequireSingleLink(string path)
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (!GetFileInformationByHandle(file.SafeFileHandle, out var info) || info.Links != 1)
            throw new InvalidDataException();
    }
    public static AssetSourceConfigResult Read(string configPath)
    {
        var roots = new Dictionary<string, string>(StringComparer.Ordinal);
        var warnings = new List<string>();
        if (!File.Exists(configPath))
            return new(roots, warnings);
        try
        {
            if ((File.GetAttributes(configPath) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException();
            RequireSingleLink(configPath);
            using var json = JsonDocument.Parse(File.ReadAllBytes(configPath));
            foreach (var entry in json.RootElement.EnumerateObject())
            {
                if (entry.Name is not ("sfx" or "music" or "image" or "ui_effect" or "editor_images"))
                {
                    warnings.Add("忽略未知资源类型：" + entry.Name);
                    continue;
                }
                try
                {
                    string path = entry.Value.GetString() ?? throw new InvalidDataException();
                    if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
                        throw new InvalidDataException();
                    path = Path.GetFullPath(path);
                    string root = Path.GetPathRoot(path) ?? throw new InvalidDataException();
                    if (new DriveInfo(root).DriveType is DriveType.Network or DriveType.NoRootDirectory || !Directory.Exists(path))
                        throw new InvalidDataException();
                    string current = root;
                    foreach (string part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                    {
                        current = Path.Combine(current, part);
                        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                            throw new InvalidDataException();
                    }
                    roots.Add(entry.Name, path);
                }
                catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException) { warnings.Add(entry.Name + "：资源目录不可用或不安全。"); }
            }
        }
        catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException) { warnings.Add("资源配置不可用或不安全。"); }
        return new(roots, warnings);
    }
}

public sealed record AssetCoverageItem(string Type, string Id, string? Name, string? LocalName, string Status, bool HasPreview, string PreviewStatus);
public sealed record AssetCoverageSummary(string Type, int Official, int Local, int MissingLocal, int LocalOnly, int NameChanged, int HasPreview, int Verified, int MissingFile, int HashMismatch, int Unverifiable);
public sealed record AssetCoverageResult(IReadOnlyList<AssetCoverageSummary> Summary, IReadOnlyList<AssetCoverageItem> Items, IReadOnlyList<AssetSearchWarning> Warnings);
public static class AssetCoverage
{
    public static AssetCoverageResult Audit(DataPack pack, IReadOnlyDictionary<string, string> roots, bool verify = false)
    {
        var items = new List<AssetCoverageItem>();
        var warnings = new List<AssetSearchWarning>();
        var summaries = new List<AssetCoverageSummary>();
        foreach (string type in new[] { "sfx", "music", "image", "ui_effect" })
        {
            var official = pack.Records.Where(x => x.Type == type).ToDictionary(x => x.Id, StringComparer.Ordinal);
            if (!roots.TryGetValue(type, out string? root))
            {
                warnings.Add(new(type, "未配置本地目录；无法计算覆盖缺口。"));
                continue;
            }
            IReadOnlyList<LocalAsset> local;
            try
            {
                local = LocalCatalog.Load(type, root);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or NotSupportedException or FormatException) { warnings.Add(new(type, "本地目录不可读取或格式无效；无法计算覆盖缺口。")); continue; }
            var byId = local.ToDictionary(x => x.Resource.Id, StringComparer.Ordinal);
            var rows = new List<AssetCoverageItem>();
            foreach (var native in official.Values)
            {
                byId.TryGetValue(native.Id, out var match);
                string status = match is null ? "missingLocal" : native.Name != match.Resource.Name ? "nameChanged" : "matched";
                rows.Add(new(type, native.Id, native.Name, match?.Resource.Name, status, match?.PreviewPath is not null, PreviewState(root, match, verify)));
            }
            foreach (var localItem in local.Where(x => !official.ContainsKey(x.Resource.Id)))
                rows.Add(new(type, localItem.Resource.Id, null, localItem.Resource.Name, "localOnly", localItem.PreviewPath is not null, PreviewState(root, localItem, verify)));
            items.AddRange(rows);
            summaries.Add(new(type, official.Count, local.Count, rows.Count(x => x.Status == "missingLocal"), rows.Count(x => x.Status == "localOnly"), rows.Count(x => x.Status == "nameChanged"), rows.Count(x => x.HasPreview), rows.Count(x => x.PreviewStatus == "verified"), rows.Count(x => x.PreviewStatus == "missingFile"), rows.Count(x => x.PreviewStatus == "hashMismatch"), rows.Count(x => x.PreviewStatus == "unverifiable")));
        }
        return new(summaries, items, warnings);
    }
    private static string PreviewState(string root, LocalAsset? asset, bool verify)
    {
        if (asset?.PreviewPath is null)
            return "noFile";
        if (!verify)
            return "notChecked";
        if (asset.PreviewSha256 is null)
            return "unverifiable";
        try
        {
            LocalCatalog.ResolvePreview(root, asset);
            return "verified";
        }
        catch (FileNotFoundException) { return "missingFile"; }
        catch (DirectoryNotFoundException) { return "missingFile"; }
        catch (InvalidDataException e) when (e.Message == "Preview hash mismatch") { return "hashMismatch"; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return "unverifiable"; }
    }
}
