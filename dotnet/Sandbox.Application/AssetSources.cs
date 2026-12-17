using System.Text.Json.Nodes;

namespace Sandbox.Application;

internal static class AssetSources
{
    internal static (Dictionary<string, string> Roots, List<string> Warnings) Read(string home)
    {
        var roots = new Dictionary<string, string>(StringComparer.Ordinal);
        var warnings = new List<string>();
        string config = Path.Combine(home, "asset-sources.json");
        if (!File.Exists(config))
            return (roots, warnings);
        try
        {
            if ((File.GetAttributes(config) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("资源配置不能是链接");
            FileIdentity.RequireSingleLink(config);
            var json = JsonNode.Parse(File.ReadAllText(config))?.AsObject() ?? throw new InvalidDataException("资源配置必须是对象");
            foreach (var pair in json)
            {
                if (pair.Key is not ("image" or "sfx" or "music"))
                {
                    warnings.Add("忽略未知资源类型：" + pair.Key);
                    continue;
                }
                try
                {
                    string path = pair.Value?.GetValue<string>() ?? throw new InvalidDataException("目录必须是字符串");
                    if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
                        throw new InvalidDataException("目录必须是本机绝对路径");
                    path = Path.GetFullPath(path);
                    string root = Path.GetPathRoot(path) ?? throw new InvalidDataException("目录无有效盘符");
                    if (new DriveInfo(root).DriveType is DriveType.Network or DriveType.NoRootDirectory)
                        throw new InvalidDataException("不支持网络目录");
                    if (!Directory.Exists(path))
                        throw new InvalidDataException("目录不存在");
                    string current = root;
                    foreach (string part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                    {
                        current = Path.Combine(current, part);
                        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                            throw new InvalidDataException("目录不能经过链接");
                    }
                    roots[pair.Key] = path;
                }
                catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
                {
                    warnings.Add(pair.Key + "：" + e.Message);
                }
            }
        }
        catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or BridgeException)
        {
            warnings.Add("资源配置不可用：" + e.Message);
        }
        return (roots, warnings);
    }
}
