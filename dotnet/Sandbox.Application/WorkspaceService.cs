using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Sandbox.Application;

internal static class WorkspaceService
{
    static string Text(JsonObject p, string key) => p[key]?.GetValue<string>() ?? throw new BridgeException("INVALID_ARGUMENT", "缺少 " + key);

    static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    static bool Within(string path, string root)
    {
        string relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    static string SafePath(string path)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new BridgeException("INVALID_ARGUMENT", "路径必须是绝对路径");
        path = Path.GetFullPath(path);
        string current = Path.GetPathRoot(path)!;
        foreach (string part in path[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new BridgeException("PATH_DENIED", "路径不能经过链接");
        }
        return path;
    }

    // All paths are relative to the output, with the source GIL renamed to the numeric id.
    sealed class PayloadSnapshot
    {
        readonly Dictionary<string, (string source, string hash)> files = new(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> directories = new(StringComparer.OrdinalIgnoreCase);

        void AddFile(string source, string relative)
        {
            SafePath(source);
            FileIdentity.RequireSingleLink(source);
            files.Add(relative, (source, Hash(source)));
        }

        void AddTree(string source, string relative)
        {
            SafePath(source);
            directories.Add(relative);
            foreach (string file in Directory.EnumerateFiles(source))
                AddFile(file, Path.Combine(relative, Path.GetFileName(file)));
            foreach (string dir in Directory.EnumerateDirectories(source))
                AddTree(dir, Path.Combine(relative, Path.GetFileName(dir)));
        }

        internal static PayloadSnapshot Capture(string level, string lua, string targetName)
        {
            var snapshot = new PayloadSnapshot();
            snapshot.AddFile(level, targetName);
            foreach (string suffix in new[] { ".comments.json", ".logsettings.pb" })
                if (File.Exists(level + suffix))
                    snapshot.AddFile(level + suffix, targetName + suffix);
            if (Directory.Exists(lua))
                snapshot.AddTree(lua, "external_lua_file");
            return snapshot;
        }

        internal string Digest(string relative) => files[relative].hash;
        internal int Count => files.Count;
        internal bool HasLua => directories.Contains("external_lua_file");

        internal void CopyTo(string destination)
        {
            foreach (string dir in directories)
                Directory.CreateDirectory(Path.Combine(destination, dir));
            foreach (var (relative, input) in files)
            {
                SafePath(input.source);
                FileIdentity.RequireSingleLink(input.source);
                string target = Path.Combine(destination, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(input.source, target, false);
                if (Hash(target) != input.hash)
                    throw new BridgeException("REVISION_CONFLICT", "复制期间源文件已变化");
            }
        }

        internal void RequireSame(PayloadSnapshot current)
        {
            if (!directories.SetEquals(current.directories) || files.Count != current.files.Count ||
                files.Any(x => !current.files.TryGetValue(x.Key, out var value) || value.hash != x.Value.hash))
                throw new BridgeException("REVISION_CONFLICT", "复制期间源文件集合已变化");
        }

        internal JsonObject Hashes()
        {
            var hashes = new JsonObject();
            foreach (var (relative, input) in files)
                hashes[relative] = input.hash;
            return hashes;
        }
    }

    internal static async Task<JsonObject> Invoke(string method, JsonObject p, string home, Action<string> validate)
    {
        string root = Path.GetFullPath(Path.Combine(home, "workspaces"));
        if (method == "workspace.create")
            return await Create(p, root, validate);
        if (method == "workspace.list")
            return await List(root, validate);
        return await Export(p, root, validate);
    }

    static async Task<JsonObject> Create(JsonObject p, string root, Action<string> validate)
    {
        string source = SafePath(Text(p, "levelPath"));
        if (!File.Exists(source) || !source.EndsWith(".gil", StringComparison.OrdinalIgnoreCase))
            throw new BridgeException("INVALID_ARGUMENT", "关卡必须是现有 GIL 文件");
        FileIdentity.RequireSingleLink(source);
        byte[] bytes = await File.ReadAllBytesAsync(source);
        if (bytes.Length < 24 || BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4)) != bytes.Length - 24)
            throw new BridgeException("INVALID_GIL", "关卡容器格式无效");
        string id = Wire.Num(bytes[20..^4], 1).ToString();
        string stem = Path.GetFileNameWithoutExtension(source);
        var prefix = Regex.Match(stem, "^[0-9]{10}(?![0-9])");
        if (!uint.TryParse(id, out uint numericId) || numericId == 0 ||
            (Regex.IsMatch(stem, "^[0-9]+$") && stem != id) || (prefix.Success && prefix.Value != id))
            throw new BridgeException("INVALID_GIL", "文件名中的关卡编号与内容冲突");
        string lua = p["luaPath"] != null ? SafePath(Text(p, "luaPath")) : SafePath(Path.Combine(Path.GetDirectoryName(source)!, "external_lua_file"));
        if (p["luaPath"] != null && !Directory.Exists(lua))
            throw new BridgeException("INVALID_ARGUMENT", "Lua 目录不存在");
        if (string.Equals(Path.TrimEndingDirectorySeparator(lua), Path.TrimEndingDirectorySeparator(Path.GetPathRoot(lua)!), StringComparison.OrdinalIgnoreCase) || Within(root, lua))
            throw new BridgeException("PATH_DENIED", "Lua 目录不能是盘符根目录或包含工作区");
        string name = id + ".gil";
        var snapshot = PayloadSnapshot.Capture(source, lua, name);
        if (snapshot.Digest(name) != Convert.ToHexStringLower(SHA256.HashData(bytes)))
            throw new BridgeException("REVISION_CONFLICT", "复制期间源关卡已变化");
        SafePath(root);
        Directory.CreateDirectory(root);
        string dir = Path.Combine(root, id + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        snapshot.CopyTo(dir);
        snapshot.RequireSame(PayloadSnapshot.Capture(source, lua, name));
        var manifest = new JsonObject { ["source"] = source, ["levelId"] = numericId, ["files"] = snapshot.Hashes() };
        if (snapshot.HasLua)
            manifest["luaSource"] = lua;
        await File.WriteAllTextAsync(Path.Combine(dir, "stage.json"), manifest.ToJsonString());
        string target = Path.Combine(dir, name);
        validate(target);
        return new JsonObject { ["status"] = "ok", ["data"] = new JsonObject { ["levelPath"] = target, ["sourcePath"] = source } };
    }

    static async Task<JsonObject> List(string root, Action<string> validate)
    {
        var rows = new List<(DateTime modified, JsonObject item)>();
        int skipped = 0;
        if (Directory.Exists(root))
        {
            SafePath(root);
            foreach (string dir in Directory.EnumerateDirectories(root))
            {
                try
                {
                    SafePath(dir);
                    string manifestPath = SafePath(Path.Combine(dir, "stage.json"));
                    FileIdentity.RequireSingleLink(manifestPath);
                    var manifest = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))?.AsObject() ?? throw new BridgeException("COPY_REQUIRED", "副本清单无效");
                    string id = manifest["levelId"]?.ToString() ?? throw new BridgeException("COPY_REQUIRED", "副本编号缺失");
                    if (!Regex.IsMatch(id, "^[0-9]+$"))
                        throw new BridgeException("COPY_REQUIRED", "副本编号无效");
                    string path = Path.Combine(dir, id + ".gil");
                    validate(path);
                    var modified = File.GetLastWriteTimeUtc(path);
                    rows.Add((modified, new JsonObject { ["levelPath"] = path, ["sourcePath"] = Text(manifest, "source"), ["levelId"] = id, ["modifiedAt"] = modified.ToString("O"), ["hasLua"] = Directory.Exists(Path.Combine(dir, "external_lua_file")) }));
                }
                catch (Exception e) when (e is BridgeException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Text.Json.JsonException or NullReferenceException)
                {
                    skipped++;
                }
            }
        }
        return new JsonObject { ["status"] = "ok", ["data"] = new JsonObject { ["items"] = new JsonArray(rows.OrderByDescending(x => x.modified).Select(x => (JsonNode)x.item).ToArray()), ["skipped"] = skipped } };
    }

    static async Task<JsonObject> Export(JsonObject p, string root, Action<string> validate)
    {
        string level = SafePath(Text(p, "levelPath"));
        validate(level);
        string destination = SafePath(Text(p, "destination"));
        if (!Directory.Exists(destination))
            throw new BridgeException("INVALID_ARGUMENT", "导出父目录不存在");
        string sourceDir = Path.GetDirectoryName(level)!;
        string stagePath = Path.Combine(sourceDir, "stage.json");
        string manifestHash = Hash(stagePath);
        var stage = JsonNode.Parse(await File.ReadAllTextAsync(stagePath))?.AsObject() ?? throw new BridgeException("COPY_REQUIRED", "副本清单无效");
        string originalDir = Path.GetDirectoryName(Path.GetFullPath(Text(stage, "source")))!;
        string? originalLua = stage["luaSource"]?.GetValue<string>();
        if (originalLua != null && !Path.IsPathFullyQualified(originalLua))
            throw new BridgeException("COPY_REQUIRED", "Lua 来源路径无效");
        if (Within(destination, root) || Within(destination, originalDir) || (originalLua != null && Within(destination, originalLua)))
            throw new BridgeException("PATH_DENIED", "导出目录与来源或工作区重叠");
        string expected = Text(p, "expectedRevision");
        string name = Path.GetFileName(level);
        string lua = Path.Combine(sourceDir, "external_lua_file");
        var snapshot = PayloadSnapshot.Capture(level, lua, name);
        string revision = snapshot.Digest(name);
        if (!string.Equals(expected, revision, StringComparison.OrdinalIgnoreCase))
            throw new BridgeException("REVISION_CONFLICT", "关卡修订已变化");
        string nonce = Guid.NewGuid().ToString("N");
        string output = Path.Combine(destination, Path.GetFileName(sourceDir) + "-export-" + nonce);
        string staging = Path.Combine(destination, ".wla-export-partial-" + nonce);
        if (Directory.Exists(output) || File.Exists(output) || Directory.Exists(staging) || File.Exists(staging))
            throw new BridgeException("COPY_FAILED", "导出目录已存在");
        Directory.CreateDirectory(staging);
        snapshot.CopyTo(staging);
        snapshot.RequireSame(PayloadSnapshot.Capture(level, lua, name));
        if (Hash(stagePath) != manifestHash)
            throw new BridgeException("REVISION_CONFLICT", "导出期间清单已变化");
        validate(level);
        Directory.Move(staging, output);
        return new JsonObject { ["status"] = "ok", ["data"] = new JsonObject { ["levelPath"] = Path.Combine(output, name), ["files"] = snapshot.Count, ["revision"] = revision } };
    }
}
