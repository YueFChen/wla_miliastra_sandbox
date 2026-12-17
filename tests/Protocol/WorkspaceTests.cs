using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Sandbox.Application;

internal static class WorkspaceTests
{
    internal static async Task Check()
    {
        string root = Path.Combine(Path.GetTempPath(), "wla-workspace-tests-" + Guid.NewGuid().ToString("N"));
        string home = Path.Combine(root, "home"), source = Path.Combine(root, "source"), export = Path.Combine(root, "export");
        Directory.CreateDirectory(source); Directory.CreateDirectory(export);
        string? oldHome = Environment.GetEnvironmentVariable("WLA_SANDBOX_HOME");
        Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", home);
        try
        {
            // field 1, value 123: a minimal length-valid container.
            byte[] gil = new byte[26]; BinaryPrimitives.WriteInt32BigEndian(gil.AsSpan(16, 4), 2); gil[20] = 8; gil[21] = 123;
            string original = Path.Combine(source, "demo-v7.gil"); await File.WriteAllBytesAsync(original, gil);
            string lua = Path.Combine(root, "scripts"); Directory.CreateDirectory(Path.Combine(lua, "empty")); await File.WriteAllTextAsync(Path.Combine(lua, "main.lua"), "return 1");
            await File.WriteAllTextAsync(original + ".comments.json", "{}");
            var bridge = new Bridge(true);
            var created = await bridge.InvokeAsync("workspace.create", new JsonObject { ["levelPath"] = original, ["luaPath"] = lua });
            string level = created["data"]!["levelPath"]!.ToString();
            if (Path.GetFileName(level) != "123.gil") throw new Exception("descriptive source did not use internal id");
            string stage = Path.Combine(Path.GetDirectoryName(level)!, "stage.json");
            var manifest = JsonNode.Parse(await File.ReadAllTextAsync(stage))!;
            if (manifest["levelId"]!.GetValue<uint>() != 123) throw new Exception("manifest id should be numeric");
            if (manifest["luaSource"]!.ToString() != lua) throw new Exception("explicit Lua source missing from manifest");
            Directory.CreateDirectory(Path.Combine(home, "workspaces", "broken"));
            var listed = await bridge.InvokeAsync("workspace.list", new());
            if (listed["data"]!["items"]!.AsArray().Count != 1 || listed["data"]!["skipped"]!.GetValue<int>() != 1 || listed["data"]!["items"]![0]!["levelId"]!.ToString() != "123" || listed["data"]!["items"]![0]!["hasLua"]!.GetValue<bool>() != true) throw new Exception("workspace list or legacy manifest failed");
            string revision = Convert.ToHexStringLower(SHA256.HashData(gil));
            async Task Reject(string method, JsonObject args, string code)
            {
                try { await bridge.InvokeAsync(method, args); throw new Exception("accepted invalid " + method); }
                catch (BridgeException e) when (e.Code == code) { }
            }
            await Reject("workspace.export", new JsonObject { ["levelPath"] = level, ["destination"] = export, ["expectedRevision"] = new string('0', 64) }, "REVISION_CONFLICT");
            await Reject("workspace.export", new JsonObject { ["levelPath"] = level, ["destination"] = source, ["expectedRevision"] = revision }, "PATH_DENIED");
            await Reject("workspace.export", new JsonObject { ["levelPath"] = level, ["destination"] = lua, ["expectedRevision"] = revision }, "PATH_DENIED");
            var second = await bridge.InvokeAsync("workspace.create", new JsonObject { ["levelPath"] = original, ["luaPath"] = lua });
            string otherCopy = Path.GetDirectoryName(second["data"]!["levelPath"]!.ToString())!;
            await Reject("workspace.export", new JsonObject { ["levelPath"] = level, ["destination"] = otherCopy, ["expectedRevision"] = revision }, "PATH_DENIED");
            var result = await bridge.InvokeAsync("workspace.export", new JsonObject { ["levelPath"] = level, ["destination"] = export, ["expectedRevision"] = revision });
            string output = result["data"]!["levelPath"]!.ToString(); string outputDir = Path.GetDirectoryName(output)!;
            if (result["data"]!["files"]!.GetValue<int>() != 3 || !File.Exists(output + ".comments.json") || !File.Exists(Path.Combine(outputDir, "external_lua_file", "main.lua")) || !Directory.Exists(Path.Combine(outputDir, "external_lua_file", "empty")) || File.Exists(Path.Combine(outputDir, "stage.json"))) throw new Exception("export contents incorrect");
            string wrong = Path.Combine(source, "456.gil"); await File.WriteAllBytesAsync(wrong, gil);
            await Reject("workspace.create", new JsonObject { ["levelPath"] = wrong }, "INVALID_GIL");
            await Reject("workspace.create", new JsonObject { ["levelPath"] = original, ["luaPath"] = root }, "PATH_DENIED");
            await Reject("workspace.create", new JsonObject { ["levelPath"] = original, ["luaPath"] = Path.GetPathRoot(root)! }, "PATH_DENIED");
            // Both legacy direct APIs still reach session validation for broader operations.
            await Reject("editor.transaction", new JsonObject { ["changes"] = new JsonArray(new JsonObject { ["operation"] = "graph.delete", ["arguments"] = new JsonObject() }), ["session"] = "invalid", ["requestId"] = "x", ["expectedRevision"] = "x", ["preview"] = true }, "UNKNOWN_SESSION");
            await Reject("editor.invoke", new JsonObject { ["session"] = "invalid", ["operation"] = "validation.open", ["arguments"] = new JsonObject() }, "UNKNOWN_SESSION");
            try { await new Bridge(false, Path.Combine(home, "workspaces")).InvokeAsync("workspace.list", new()); throw new Exception("MCP workspace list accepted"); } catch (BridgeException e) when (e.Code == "PATH_DENIED") { }
            Console.WriteLine("workspace creation, manifest, export, and guards passed");
        }
        finally
        {
            Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", oldHome);
            Directory.Delete(root, true);
        }
    }
}
