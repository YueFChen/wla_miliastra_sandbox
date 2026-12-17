using System.Text;

internal static class LuaFiles
{
    // The native external-script loader calls File.ReadAllText. A file encoding mark is
    // consumed here, before the decoded text is stored in f5 or passed to the compiler.
    internal static byte[] ReadLuaSource(string path) =>
        Encoding.UTF8.GetBytes(File.ReadAllText(path, new UTF8Encoding(false, true)));

    internal static string? SafeLuaPath(string folder, string name)
    {
        if (Path.IsPathRooted(name) || name.Contains(':') || !Path.GetExtension(name).Equals(".lua", StringComparison.OrdinalIgnoreCase))
            return null;
        var path = Path.GetFullPath(Path.Combine(folder, name));
        if (!path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return null;
        for (FileSystemInfo? item = new FileInfo(path); item != null; item = new DirectoryInfo(item.FullName).Parent)
        {
            if (item.Exists && item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return null;
            if (item.FullName.Equals(folder, StringComparison.OrdinalIgnoreCase))
                break;
        }
        return path;
    }

}
