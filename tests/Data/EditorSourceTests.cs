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
        Reject(() => EditorSources.Load("relative"));
        Reject(() => EditorSources.Load(@"\\server\share"));
        var root = Path.Combine(Path.GetTempPath(), "wla-editor-source-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "config.ini"), "game_version=7\nwpf_version=" + SupportedProfile.Version + "\n", new UTF8Encoding(true));
            Reject(() => EditorSources.Load(root));
            File.WriteAllText(Path.Combine(root, "config.ini"), "game_version=7.3.0\nwpf_version=" + SupportedProfile.Version + "\nwpf_version=" + SupportedProfile.Version + "\n");
            Reject(() => EditorSources.Load(root));
            File.WriteAllText(Path.Combine(root, "config.ini"), "game_version=7.3.0\nwpf_version=" + SupportedProfile.Version + "\n");
            File.WriteAllText(Path.Combine(root, "beyond_pkg_version"), "\uFEFF{\"remoteName\":\"BeyondAssets/BeyondAssistEditor/../bad\",\"md5\":\"00000000000000000000000000000000\"}\n");
            Reject(() => EditorSources.Load(root));
        }
        finally { Directory.Delete(root, true); }
        var game = Environment.GetEnvironmentVariable("WLA_TEST_GAME");
        if (string.IsNullOrEmpty(game))
            return;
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
