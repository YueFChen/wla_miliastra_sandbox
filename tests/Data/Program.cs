using Miliastra.Data;
using Miliastra.Assets;
ArchitectureTests.Check();
if (args is ["--architecture"])
    return;
if (args.Length != 0 && args is not ["--sources"])
    throw new ArgumentException("Expected no arguments, --architecture, or --sources");
EditorSourceTests.Check();
AudioSourceTests.Check();
NativeAudioTests.Check();
AudioBindingTests.Run();
VisualBindingTests.Run();
VisualPreviewTests.Run();
if (args is ["--sources"])
    return;
var root = Environment.GetEnvironmentVariable("WLA_DATA_TEST_ROOT") ?? throw new Exception("Set WLA_DATA_TEST_ROOT");
var old = DataPack.Load(Path.Combine(root, "previous"));
var now = DataPack.Load(Path.Combine(root, "current"));
if (DataPack.LoadSupported(Path.Combine(root, "current")).PackSha256 != now.PackSha256) throw new Exception("Profile rejected");
try { DataPack.LoadSupported(Path.Combine(root, "previous")); throw new Exception("Unsupported profile accepted"); } catch (InvalidDataException) { }
AssetSearchTests.Check(now);
NodeTests.Check(old, now);
if (old.Version == now.Version || now.Records.Count == 0) throw new Exception("Version or index");
foreach (var p in new[] { old, now }) { foreach (var group in p.Records.GroupBy(x => x.Type)) Console.WriteLine($"{p.Version} {group.Key} {group.Count()}"); if (p.Search("sfx", null, 10).Any(x => x.Type != "sfx")) throw new Exception("Type search"); if (new AssetSearch(p).Search("music", null, 1).Count > 1) throw new Exception("Limit"); }
try { now.Search(limit: 0); throw new Exception("accepted invalid limit"); } catch (ArgumentOutOfRangeException) { }
var temp = Path.Combine(Path.GetTempPath(), "wla-data-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try { foreach (var f in Directory.GetFiles(Path.Combine(root, "current"))) File.Copy(f, Path.Combine(temp, Path.GetFileName(f))); File.AppendAllText(Path.Combine(temp, "node_defs.json"), " "); try { DataPack.Load(temp); throw new Exception("accepted bad hash"); } catch (InvalidDataException) { } } finally { Directory.Delete(temp, true); }
foreach (var (type, a, b) in new[] { ("sfx", 1997, 2047), ("music", 188, 207), ("icon", 658, 951), ("effect", 3195, 3569), ("object", 2958, 3341), ("node_definition", 744, 832) }) { if (old.Records.Count(r => r.Type == type) != a || now.Records.Count(r => r.Type == type) != b) throw new Exception("Unexpected baseline count: " + type); }
var idle = new IdleLease(TimeSpan.FromMilliseconds(20));
Thread.Sleep(30);
if (!idle.Expired(false) || idle.Expired(true)) throw new Exception("Idle lease editor protection failed");
idle.Touch();
if (idle.Expired(false)) throw new Exception("Idle lease renewal failed");
var mixedWire = Wire.Join(Wire.UInt(1, 17), new byte[] { 0x15, 1, 2, 3, 4 }, Wire.Blob(3, new byte[] { 9 }));
var appFields = Sandbox.Application.Wire.Fields(mixedWire).ToArray();
if (appFields.Length != 3 || appFields[1].Type != 5 || !Sandbox.Application.Wire.Values(mixedWire, 2).Single().SequenceEqual(new byte[] { 1, 2, 3, 4 })) throw new Exception("Shared fixed-width wire mismatch");
try { _ = Sandbox.Application.Wire.Fields(new byte[] { 8, 255, 255, 255, 255, 255, 255, 255, 255, 255, 2 }).ToArray(); throw new Exception("Overflow accepted"); } catch (InvalidDataException) { }
var bindings = new TransactionBindings();
bindings.Add("graph", new System.Text.Json.Nodes.JsonObject { ["id"] = "123" });
var resolved = bindings.Resolve(System.Text.Json.Nodes.JsonNode.Parse("{\"nested\":[{\"$ref\":\"graph.id\"}]}")!);
if (resolved["nested"]![0]!.GetValue<string>() != "123") throw new Exception("Transaction binding failed");
try { bindings.Resolve(System.Text.Json.Nodes.JsonNode.Parse("{\"$ref\":\"missing.id\"}")!); throw new Exception("Unknown binding accepted"); } catch (InvalidDataException) { }
var original = Wire.Join(Wire.UInt(1, 7), Wire.Blob(99, new byte[] { 9, 8, 7 }));
var changed = Wire.MergeFields(original, Wire.UInt(1, 7), Wire.UInt(1, 8));
if (Wire.Num(changed, 1) != 8 || !Wire.One(changed, 99).SequenceEqual(new byte[] { 9, 8, 7 })) throw new Exception("Unknown field lost");
try { _ = Wire.Raw(new byte[] { 10, 3, 1 }).ToArray(); throw new Exception("Truncated field accepted"); } catch (InvalidDataException) { }
var localRoots = new[] { ("sfx", Environment.GetEnvironmentVariable("WLA_TEST_SFX"), 1997), ("music", Environment.GetEnvironmentVariable("WLA_TEST_MUSIC"), 188), ("image", Environment.GetEnvironmentVariable("WLA_TEST_IMAGES"), 1578), ("ui_effect", Environment.GetEnvironmentVariable("WLA_TEST_UI_EFFECTS"), 196) };
foreach (var (type, path, count) in localRoots)
{
    if (path is null)
        continue;
    var local = LocalCatalog.Load(type, path);
    if (local.Count != count)
        throw new Exception("Local catalog count: " + type);
    if (type != "music")
        _ = LocalCatalog.ResolvePreview(path, local.First(x => x.PreviewPath is not null));
    else if (local.Any(x => x.PreviewPath is not null))
        throw new Exception("Unexpected music preview");
}
try { LocalCatalog.ResolvePreview(root, new LocalAsset(new ResourceRecord("sfx", "1"), "../escape", "00", "test")); throw new Exception("Path traversal accepted"); } catch (InvalidDataException) { }
var levelDir = Path.Combine(Path.GetTempPath(), "wla-level-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(levelDir);
try
{
    var snapshot = Directory.CreateDirectory(Path.Combine(levelDir, "data", "current")).FullName;
    foreach (string file in DataPack.RequiredFiles.Append("manifest.json"))
        File.Copy(Path.Combine(root, "current", file), Path.Combine(snapshot, file));
    Environment.SetEnvironmentVariable("WLA_SANDBOX_HOME", levelDir);
    var levelPath = Path.Combine(levelDir, "1073741825.gil");
    var body = Wire.UInt(1, 1073741825);
    var gil = new byte[body.Length + 24];
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(gil, gil.Length - 4);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(gil.AsSpan(16), body.Length);
    body.CopyTo(gil, 20);
    File.WriteAllBytes(levelPath, gil);
    var level = new LevelEdits(levelPath);
    var initial = level.Open();
    var candidate = level.Commit(initial.Revision, bytes => Wire.Join(bytes, Wire.UInt(777, 42)), preview: true);
    if (!File.ReadAllBytes(levelPath).SequenceEqual(gil) || candidate.SequenceEqual(initial.Revision))
        throw new Exception("Preview changed file");
    var saved = level.Commit(initial.Revision, bytes => Wire.Join(bytes, Wire.UInt(777, 42)));
    if (!candidate.SequenceEqual(saved) || !Snapshot.ReadRoot(File.ReadAllBytes(levelPath)).SequenceEqual(Wire.Join(body, Wire.UInt(777, 42))))
        throw new Exception("Commit mismatch");
    try
    {
        level.Commit(initial.Revision, bytes => bytes);
        throw new Exception("Stale revision accepted");
    }
    catch (IOException) { }
    if (!Directory.Exists(Path.Combine(levelDir, "TCP平台备份")))
        throw new Exception("Missing backup");
}
finally { Directory.Delete(levelDir, true); }
if (Environment.GetEnvironmentVariable("WLA_TEST_LEVEL") is string sourceLevel)
{
    var isolated = Path.Combine(Path.GetTempPath(), "wla-real-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(isolated);
    try
    {
        string path = Path.Combine(isolated, Path.GetFileName(sourceLevel));
        File.Copy(sourceLevel, path);
        var realOriginal = File.ReadAllBytes(path);
        var luaSource = Path.Combine(Path.GetDirectoryName(sourceLevel)!, "external_lua_file");
        if (Directory.Exists(luaSource))
        {
            foreach (var file in Directory.GetFiles(luaSource, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(isolated, "external_lua_file", Path.GetRelativePath(luaSource, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }
        var report = ContentValidation.Scan(path, realOriginal, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(realOriginal)), null);
        if (report.Results.Any(r => r.Status == "error"))
            throw new Exception("Validation reported errors on baseline");
        var actual = new LevelEdits(path);
        var opened = actual.Open();
        string revision = Convert.ToHexStringLower(opened.Revision);
        string id = actual.Backup(revision, "regression")["id"]!.GetValue<string>();
        var graphArgs = new System.Text.Json.Nodes.JsonObject { ["family"] = "20004", ["id"] = "1073741827" };
        var delete = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["operation"] = "graph.delete", ["arguments"] = graphArgs });
        try
        {
            _ = actual.ApplyMcpChanges(Snapshot.ReadRoot(realOriginal), delete, new());
            throw new Exception("Mounted player graph deletion accepted");
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("PlayerBP")) { }
        var signalDelete = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["operation"] = "signal.delete", ["arguments"] = new System.Text.Json.Nodes.JsonObject { ["name"] = "CT_SaveWords" } });
        try
        {
            _ = actual.ApplyMcpChanges(Snapshot.ReadRoot(realOriginal), signalDelete, new());
            throw new Exception("Referenced signal deletion accepted");
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("引用")) { }
        var change = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["operation"] = "graph.rename", ["arguments"] = new System.Text.Json.Nodes.JsonObject { ["family"] = "20004", ["id"] = "1073741827", ["name"] = "测试名称" } });
        var previewRevision = actual.Commit(opened.Revision, r => actual.ApplyMcpChanges(r, change, new()), true);
        if (!File.ReadAllBytes(path).SequenceEqual(realOriginal))
            throw new Exception("Real preview wrote file");
        var after = actual.Commit(opened.Revision, r => actual.ApplyMcpChanges(r, change, new()));
        if (!previewRevision.SequenceEqual(after))
            throw new Exception("Real transaction differs from preview");
        var luaFile = Directory.GetFiles(Path.Combine(isolated, "external_lua_file"), "*", SearchOption.AllDirectories).FirstOrDefault();
        var luaOriginal = luaFile is null ? null : File.ReadAllBytes(luaFile);
        if (luaFile is not null)
            File.AppendAllText(luaFile, "\n-- temporary test\n");
        string afterHex = Convert.ToHexStringLower(after);
        var restorePreview = actual.Restore(afterHex, id, true);
        if (restorePreview["candidateRevision"]!.GetValue<string>() != revision)
            throw new Exception("Restore preview mismatch");
        _ = actual.Restore(afterHex, id, false);
        if (!File.ReadAllBytes(path).SequenceEqual(realOriginal) || (luaFile is not null && !File.ReadAllBytes(luaFile).SequenceEqual(luaOriginal!)))
            throw new Exception("Backup restore mismatch");
        if (Environment.GetEnvironmentVariable("WLA_TEST_GIA") is string gia)
        {
            var giaBytes = File.ReadAllBytes(gia);
            var docs = AssetLibrary.ReadPackage(gia, System.Security.Cryptography.SHA256.HashData(giaBytes));
            var imported = actual.ImportPackage(opened.Revision, docs);
            if (imported.Revision.SequenceEqual(opened.Revision))
                throw new Exception("GIA import produced no revision");
            _ = actual.Open();
            _ = actual.Restore(Convert.ToHexStringLower(imported.Revision), id, false);
            if (!File.ReadAllBytes(path).SequenceEqual(realOriginal))
                throw new Exception("Post-import restore mismatch");
        }
    }
    finally { Directory.Delete(isolated, true); }
}
Console.WriteLine("Data, local catalogs, wire and workspace transaction checks passed");
