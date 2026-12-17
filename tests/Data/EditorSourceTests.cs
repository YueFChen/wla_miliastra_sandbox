using Miliastra.Data;
using System.Text;
internal static class EditorSourceTests
{
    public static void Check()
    {
        static void Reject(Action action)
        {
            try
            {
                action();
            }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid editor source accepted");
        }
        if (EditorSources.CheckVersion(null).Status != "notConfigured") throw new Exception("Missing configuration");
        Reject(() => EditorSources.Load("relative"));
        Reject(() => EditorSources.Load(@"\\server\share"));
        var root = Path.Combine(Path.GetTempPath(), "wla-editor-source-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            if (EditorSources.CheckVersion(root).Status != "unavailable") throw new Exception("Missing config");
            File.WriteAllText(Path.Combine(root, "config.ini"), "game_version=secret-value\nwpf_version=99.0.1\n");
            var malformed = EditorSources.CheckVersion(root);
            if (malformed.Status != "sourceChanged" || malformed.GameVersion != null || malformed.EditorVersion != null) throw new Exception("Malformed version exposed");
            if (EditorSources.CheckVersion(root + "\0").Status != "unavailable") throw new Exception("Invalid path");
            File.WriteAllText(Path.Combine(root, "config.ini"), "game_version=99.0\nwpf_version=99.0.1\n");
            var changed = EditorSources.CheckVersion(root);
            if (changed.Status != "versionChanged" || changed.GameVersion != "99.0" || changed.EditorVersion != "99.0.1") throw new Exception("Version change");
            File.WriteAllText(Path.Combine(root, "config.ini"), "game_version=7\nwpf_version=" + SupportedProfile.Version + "\n", new UTF8Encoding(true));
            Reject(() => EditorSources.Load(root));
            File.WriteAllText(Path.Combine(root, "config.ini"), "game_version=7.3.0\nwpf_version=" + SupportedProfile.Version + "\nwpf_version=" + SupportedProfile.Version + "\n");
            Reject(() => EditorSources.Load(root));
            File.WriteAllText(Path.Combine(root, "config.ini"), "game_version=7.3.0\nwpf_version=" + SupportedProfile.Version + "\n");
            File.WriteAllText(Path.Combine(root, "beyond_pkg_version"), "\uFEFF{\"remoteName\":\"BeyondAssets/BeyondAssistEditor/../bad\",\"md5\":\"00000000000000000000000000000000\"}\n");
            Reject(() => EditorSources.Load(root));
            if (EditorSources.CheckVersion(root).Status != "sourceChanged") throw new Exception("Invalid manifest");
        }
        finally { Directory.Delete(root, true); }
        var game = Environment.GetEnvironmentVariable("WLA_TEST_GAME");
        if (string.IsNullOrEmpty(game))
            return;
        var report = EditorSources.CheckVersion(game);
        if (report.Status != "verified" || report.SourceSha256 != SupportedProfile.EditorSourceSha256 || report.EditorDllMd5 != SupportedProfile.EditorDllMd5) throw new Exception("Version verification failed");
        var sources = EditorSources.Load(game);
        var nodes = NodeCatalog.Parse(sources.NodeJson);
        if (nodes.Nodes.Count != 832 || nodes.Nodes.Sum(x => x.NativeKeys?.Count ?? 0) != 951 || sources.Prefabs.Count != 3341 || sources.Prefabs.Values.Count(x => x.ModelId.HasValue) != 3338 || sources.InputFiles != 4175 || sources.SourceSha256 != SupportedProfile.EditorSourceSha256)
            throw new Exception("Editor source baseline mismatch");
        var baseline = Environment.GetEnvironmentVariable("WLA_DATA_TEST_ROOT");
        if (DataPack.Hash(sources.NodeJson) != "18defcf38755c2aaf1e3835d0f2a69edb0668f0596dd422275b1ea41c66ba18a")
            throw new Exception("Node JSON differs from the reviewed editor reconstruction");
        if (!string.IsNullOrEmpty(baseline))
        {
            var pack = DataPack.LoadSupported(Path.Combine(baseline, "current"));
            var inspection = EditorBinding.Inspect(sources, pack);
            bool preferred = pack.PackSha256 == SupportedProfile.PackSha256;
            if (inspection.NodeDataMatches != preferred || inspection.ModelDataMatches != true ||
                inspection.PrefabBodiesMatch != true || inspection.BaselineSha256 != pack.PackSha256 ||
                !inspection.Fields.Any(x => x is { Name: "object_names", Source: "supplement" }))
                throw new Exception("Source inspection cannot distinguish the reviewed packs");
        }
        Console.WriteLine("Native nodes, prefabs, models and source attribution verified");
    }
}
