using System.Text.Json.Nodes;
using Sandbox.Application;

internal static class DataQueryTests
{
    private static async Task CheckToolList()
    {
        string dll = Path.Combine(AppContext.BaseDirectory, "Miliastra.Bridge.dll");
        string host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(host)
        {
            ArgumentList = { dll },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            UseShellExecute = false
        }) ?? throw new InvalidOperationException("Failed to start MCP");
        await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        process.StandardInput.Close();
        string? line = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15));
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        if (process.ExitCode != 0 || line is null)
            throw new Exception("MCP tools/list process failed");
        var reply = JsonNode.Parse(line) ?? throw new Exception("Missing JSON-RPC response");
        var listed = reply["result"]!["tools"]!.AsArray();
        if (listed.Any(x => x?["name"]?.ToString() == "data.compare"))
            throw new Exception("MCP exposed data.compare");
        JsonNode Tool(string name) => listed.Single(x => x?["name"]?.ToString() == name)!;
        foreach (string name in new[] { "data.status", "data.check_version", "data.sources", "audio.bindings", "visual.bindings", "sources.search", "node.definition", "assets.search", "assets.audit" })
            if (Tool(name)["description"]!.ToString().Contains("仅操作已登记工作副本") ||
            Tool(name)["inputSchema"]!["properties"]!["session"] != null)
                throw new Exception("Query tool claims a workspace is required");
        var audio = Tool("audio.bindings")["inputSchema"]!;
        var visual = Tool("visual.bindings")["inputSchema"]!;
        if (visual["additionalProperties"]?.GetValue<bool>() != false || visual["required"]!.AsArray().Count != 0 ||
            visual["properties"]!["type"]!["enum"]!.AsArray().Count != 5 ||
            visual["properties"]!["query"]!["maxLength"]!.GetValue<int>() != 128 ||
            visual["properties"]!["offset"]!["minimum"]!.GetValue<int>() != 0 ||
            visual["properties"]!["limit"]!["default"]!.GetValue<int>() != 20 ||
            visual["properties"]!["verify"]!["default"]!.GetValue<bool>() != false)
            throw new Exception("Incorrect visual schema");
        if (audio["additionalProperties"]?.GetValue<bool>() != false || audio["required"]!.AsArray().Count != 0 ||
            audio["properties"]!["type"]!["enum"]!.AsArray().Count != 2 ||
            audio["properties"]!["status"]!["enum"]!.AsArray().Count != 3 ||
            audio["properties"]!["query"]!["maxLength"]!.GetValue<int>() != 128 ||
            audio["properties"]!["offset"]!["minimum"]!.GetValue<int>() != 0 ||
            audio["properties"]!["limit"]!["default"]!.GetValue<int>() != 20)
            throw new Exception("Incorrect audio schema");
        var searchSchema = Tool("assets.search")["inputSchema"]!["properties"]!;
        var auditSchema = Tool("assets.audit")["inputSchema"]!["properties"]!;
        if (searchSchema["type"]?["enum"] != null ||
            searchSchema["type"]?["maxLength"]?.GetValue<int>() != 128 ||
            searchSchema["limit"]?["maximum"]?.GetValue<int>() != 1000 ||
            searchSchema["query"]?["maxLength"]?.GetValue<int>() != 32768 ||
            auditSchema["limit"]?["maximum"]?.GetValue<int>() != 100 ||
            auditSchema["offset"]?["minimum"]?.GetValue<int>() != 0 ||
            auditSchema["verify"]?["default"]?.GetValue<bool>() != false ||
            auditSchema["type"]?["enum"]?.AsArray().Count != 4 ||
            auditSchema["status"]?["enum"]?.AsArray().Count != 4 ||
            Tool("node.definition")["inputSchema"]?["properties"]?["id"]?["maxLength"]?.GetValue<int>() != 32 ||
            Tool("node.definition")["inputSchema"]?["properties"]?["source"]?["enum"]?.AsArray().Count != 2 ||
            Tool("sources.search")["inputSchema"]?["properties"]?["limit"]?["maximum"]?.GetValue<int>() != 100 ||
            Tool("data.check_version")["inputSchema"]?["properties"]?.AsObject().Count != 0 ||
            Tool("data.sources")["inputSchema"]?["properties"]?.AsObject().Count != 0)
            throw new Exception("Incorrect MCP query schema");
        Console.WriteLine("Sessionless MCP tool descriptions and schemas passed");
    }

    internal static async Task Check()
    {
        var contract = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contract.json")))!;
        foreach (var method in contract["methods"]!.AsObject())
        {
            bool valid = method.Key.Split('.').All(part => part.Length > 0 &&
                part[0] is >= 'a' and <= 'z' &&
                part.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_'));
            if (!valid) throw new Exception($"Invalid host method name: {method.Key}");
        }
        if (contract["methods"]?["data.check_version"] is null || contract["methods"]?["data.checkVersion"] is not null)
            throw new Exception("Incorrect version check contract method");
        await CheckToolList();
        string isolated = Path.Combine(Path.GetTempPath(), "wla-source-query-" + Guid.NewGuid().ToString("N"));
        string? oldHome = Environment.GetEnvironmentVariable("WLA_SANDBOX_HOME");
        try
        {
            Directory.CreateDirectory(isolated);
            Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", isolated);
            var bridge = new Bridge(false, isolated);
            var version = await bridge.InvokeAsync("data.check_version", new JsonObject());
            if (version["data"]?["status"]?.ToString() != "notConfigured" || version["data"]?["expectedGameVersion"] == null)
                throw new Exception("Version check must work without configuration or data pack");
            string configPath = Path.Combine(isolated, "game-path.txt");
            async Task CheckUnavailableConfig()
            {
                var result = await bridge.InvokeAsync("data.check_version", new JsonObject());
                if (result["data"]?["status"]?.ToString() != "unavailable" ||
                    result.ToJsonString().Contains(isolated, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Invalid configuration must be unavailable without exposing its path");
                try
                {
                    await bridge.InvokeAsync("data.sources", new JsonObject());
                    throw new Exception("Invalid configuration accepted by source query");
                }
                catch (BridgeException e) when (e.Code == "SOURCE_UNAVAILABLE") { }
            }
            Directory.CreateDirectory(configPath);
            await CheckUnavailableConfig();
            Directory.Delete(configPath);
            File.WriteAllText(configPath, new string('x', 65537));
            await CheckUnavailableConfig();
            File.Delete(configPath);
            foreach (var (method, args, code) in new[] {
                ("visual.bindings", new JsonObject { ["path"] = "x" }, "INVALID_ARGUMENT"),
                ("visual.bindings", new JsonObject { ["type"] = "sfx" }, "INVALID_ARGUMENT"),
                ("visual.bindings", new JsonObject { ["query"] = new string('x', 129) }, "INVALID_ARGUMENT"),
                ("visual.bindings", new JsonObject { ["offset"] = -1 }, "INVALID_ARGUMENT"),
                ("visual.bindings", new JsonObject { ["limit"] = 0 }, "INVALID_ARGUMENT"),
                ("visual.bindings", new JsonObject { ["limit"] = 101 }, "INVALID_ARGUMENT"),
                ("visual.bindings", new JsonObject { ["verify"] = "true" }, "INVALID_ARGUMENT"),
                ("visual.bindings", new JsonObject(), "VISUAL_INDEX_MISSING"),
                ("audio.bindings", new JsonObject { ["path"] = "x" }, "INVALID_ARGUMENT"),
                ("audio.bindings", new JsonObject { ["type"] = "image" }, "INVALID_ARGUMENT"),
                ("audio.bindings", new JsonObject { ["status"] = "bad" }, "INVALID_ARGUMENT"),
                ("audio.bindings", new JsonObject { ["query"] = new string('x', 129) }, "INVALID_ARGUMENT"),
                ("audio.bindings", new JsonObject { ["offset"] = -1 }, "INVALID_ARGUMENT"),
                ("audio.bindings", new JsonObject { ["limit"] = 0 }, "INVALID_ARGUMENT"),
                ("audio.bindings", new JsonObject { ["limit"] = 101 }, "INVALID_ARGUMENT"),
                ("audio.bindings", new JsonObject(), "AUDIO_INDEX_MISSING"),
                ("data.check_version", new JsonObject { ["path"] = "x" }, "INVALID_ARGUMENT"),
                ("data.sources", new JsonObject { ["path"] = "x" }, "INVALID_ARGUMENT"),
                ("sources.search", new JsonObject { ["type"] = "object", ["path"] = "x" }, "INVALID_ARGUMENT"),
                ("sources.search", new JsonObject { ["type"] = "object", ["limit"] = 101 }, "INVALID_ARGUMENT"),
                ("data.sources", new JsonObject(), "SOURCE_UNAVAILABLE"),
                ("node.definition", new JsonObject { ["id"] = "1", ["source"] = "editor" }, "SOURCE_UNAVAILABLE") })
            {
                try
                {
                    await bridge.InvokeAsync(method, args);
                    throw new Exception("Expected query failure");
                }
                catch (BridgeException e) when (e.Code == code) { }
            }
            File.WriteAllText(Path.Combine(isolated, "visual-bindings.json"), "{}");
            try
            {
                await bridge.InvokeAsync("visual.bindings", new JsonObject());
                throw new Exception("Invalid visual index accepted");
            }
            catch (BridgeException e) when (e.Code == "INVALID_VISUAL_INDEX") { }
        }
        finally { Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", oldHome); if (Directory.Exists(isolated)) Directory.Delete(isolated, true); }
        string? root = Environment.GetEnvironmentVariable("WLA_DATA_TEST_ROOT");
        if (string.IsNullOrEmpty(root))
        {
            Console.WriteLine("Data query tests skipped: WLA_DATA_TEST_ROOT unset");
            return;
        }
        string home = Path.Combine(Path.GetTempPath(), "wla-query-" + Guid.NewGuid().ToString("N"));
        string? previous = Environment.GetEnvironmentVariable("WLA_SANDBOX_HOME");
        try
        {
            string target = Path.Combine(home, "data", "current");
            Directory.CreateDirectory(target);
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "current")))
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", home);
            using var embedded = typeof(Miliastra.Data.SupportedProfile).Assembly.GetManifestResourceStream("Miliastra.Data.editor-profile.json")!;
            using var bytes = new MemoryStream();
            embedded.CopyTo(bytes);
            string profileText = System.Text.Encoding.UTF8.GetString(bytes.ToArray()).TrimStart('\uFEFF');
            if (!Miliastra.Data.SupportedProfile.Matches(System.Text.Encoding.UTF8.GetBytes("\uFEFF\n" + profileText + "\r\n")))
                throw new Exception("Equivalent profile rejected");
            var altered = JsonNode.Parse(profileText)!.AsObject();
            altered["dataVersion"] = "altered";
            if (Miliastra.Data.SupportedProfile.Matches(System.Text.Encoding.UTF8.GetBytes(altered.ToJsonString())))
                throw new Exception("Changed profile accepted");
            if (Miliastra.Data.SupportedProfile.Matches(System.Text.Encoding.UTF8.GetBytes("{")))
                throw new Exception("Malformed profile accepted");
            var trusted = new Bridge(true, home);
            var comparison = await trusted.InvokeAsync("data.compare", new JsonObject { ["baselinePath"] = Path.Combine(root, "previous") });
            var summary = comparison["data"]?["nodeSummary"] ?? throw new Exception("Missing node summary");
            if (summary["coverageOnlyChanges"] is null || summary["truncatedPins"] is null || summary["confirmed"] is not JsonArray confirmed || confirmed.Count > 100 || comparison["data"]?["countsMeaning"] is null)
                throw new Exception("Incomplete node summary");
            if (confirmed.Any(c => c?["id"] is null || c?["categories"] is not JsonArray))
                throw new Exception("Invalid confirmed node item");
            var bridge = new Bridge(false, home);
            var status = await bridge.InvokeAsync("data.status", new());
            if (status["data"]?["version"]?.ToString() != "7.3.0.49816948")
                throw new Exception("status data missing");
            var audit = await bridge.InvokeAsync("assets.audit", new());
            if (audit["data"]?["items"]?.AsArray().Count != 0)
                throw new Exception("unconfigured catalog produced items");
            foreach (var (method, args) in new[] { ("data.status", new JsonObject { ["path"] = "x" }), ("assets.audit", new JsonObject { ["root"] = "x" }), ("assets.audit", new JsonObject { ["limit"] = 101 }), ("assets.search", new JsonObject { ["type"] = new string('x', 129) }), ("assets.search", new JsonObject { ["query"] = new string('x', 32769) }), ("node.definition", new JsonObject { ["id"] = new string('x', 33) }), ("node.definition", new JsonObject { ["id"] = "missing", ["path"] = "x" }) })
            {
                try
                {
                    await bridge.InvokeAsync(method, args);
                    throw new Exception("invalid parameters accepted");
                }
                catch (BridgeException e) when (e.Code == "INVALID_ARGUMENT") { }
            }
            try
            {
                await bridge.InvokeAsync("data.compare", new JsonObject { ["baselinePath"] = Path.Combine(root, "previous") });
                throw new Exception("MCP compare accepted");
            }
            catch (BridgeException e) when (e.Code == "PATH_DENIED") { }
            string sfx = Path.Combine(home, "sfx");
            Directory.CreateDirectory(sfx);
            await File.WriteAllTextAsync(Path.Combine(sfx, "catalog.json"), "{\"entries\":[{\"id\":\"10001\",\"name\":\"local\",\"audio_file\":\"missing.wav\",\"wav_sha256\":\"00\"}]}");
            await File.WriteAllTextAsync(Path.Combine(home, "asset-sources.json"), new JsonObject { ["sfx"] = sfx }.ToJsonString());
            audit = await bridge.InvokeAsync("assets.audit", new JsonObject { ["type"] = "sfx", ["limit"] = 1 });
            if (audit["data"]?["items"]?[0]?["previewStatus"]?.ToString() != "notChecked")
                throw new Exception("verify must default false");
            Console.WriteLine("Data query protocol checks passed");
        }
        finally { Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", previous); if (Directory.Exists(home)) Directory.Delete(home, true); }
    }
}
