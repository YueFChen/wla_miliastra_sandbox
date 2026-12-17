using Miliastra.Assets;
using Miliastra.Data;

public static class VisualBindingTests
{
    public static void Run()
    {
        Expect<ArgumentException>(() => VisualBindings.Query("relative", null, type: "bad"));
        Expect<ArgumentOutOfRangeException>(() => VisualBindings.Query("relative", null, limit: 0));
        Expect<ArgumentOutOfRangeException>(() => VisualBindings.Query("relative", null, limit: 101));
        Expect<ArgumentException>(() => VisualBindings.Query("relative", null, query: new string('x', 129)));
        Expect<ArgumentOutOfRangeException>(() => VisualBindings.Query("relative", null, offset: -1));
        Expect<InvalidDataException>(() => VisualBindings.Query("relative", null));
        string? game = Environment.GetEnvironmentVariable("WLA_TEST_VISUAL_GAME");
        if (string.IsNullOrWhiteSpace(game))
            return;
        string config = Environment.GetEnvironmentVariable("WLA_TEST_VISUAL_CONFIG") ?? throw new Exception("Missing visual config");
        string directory = Environment.GetEnvironmentVariable("WLA_TEST_VISUAL_DIR") ?? throw new Exception("Missing visual test directory");
        string output = Path.Combine(directory, "visual-" + Guid.NewGuid().ToString("N") + ".json");
        var result = VisualBindings.Build(game, config, output);
        if (result.IndexSha256 != SupportedProfile.VisualIndexSha256)
            throw new Exception("Visual fingerprint mismatch");
        var all = VisualBindings.Query(output, null);
        var counts = new Dictionary<string, int> { ["object"] = 3341, ["icon"] = 951, ["effect"] = 3569, ["image"] = 1730, ["ui_effect"] = 196 };
        if (all.Summary.Count != counts.Count || all.Summary.Any(x => counts[x.Type] != x.Total))
            throw new Exception("Visual counts differ");
        if (all.Summary.Single(x => x.Type == "icon").Named != 20)
            throw new Exception("Icon names differ");
        if (VisualBindings.Query(output, null, limit: 100).Items.Count != 100)
            throw new Exception("Maximum limit failed");
        var namedIcon = VisualBindings.Query(output, null, "icon", "1").Items.First();
        var unnamedIcon = VisualBindings.Query(output, null, "icon", "100001").Items.First();
        var effect = VisualBindings.Query(output, null, "effect", "10").Items.First();
        if (namedIcon.NameSource != "BeyondIcon.JEDPNIDICDG" || unnamedIcon.NameSource is not null ||
            effect.NameSource != "BeyondEffect.LEMCMECBMGO") throw new Exception("Name evidence failed");
        var ranked = VisualBindings.Query(output, null, "object", "20001224").Items;
        if (ranked.Count < 2 || ranked[0].Id != "20001224" || !ranked.Any(x => x.Id == "10003001" && x.ModelId == "20001224"))
            throw new Exception("Exact ID must precede matching model ID");
        var image = VisualBindings.Query(output, null, "image", "100001").Items.First();
        if (image.Id != "100001" || image.ResourceId != "100001" || image.Category != "基础形状" || image.Width != 256 || image.Height != 256 || image.ResourceKey != "16415238974626962493" || image.AssetName != "UI_UGC_CustomShape_Square")
            throw new Exception("Image query failed");
        var ui = VisualBindings.Query(output, null, "ui_effect", "3497723387515133877").Items.First();
        if (ui.Id != "10001001" || ui.IconPathHash != "3497723387515133877" || ui.ResourceKey != "16020033335902037991")
            throw new Exception("64-bit hash query failed");
        if (VisualBindings.Query(output, null, "image", "16415238974626962493").Items.First().Id != "100001")
            throw new Exception("Resource key search failed");
        if (VisualBindings.Query(output, null, offset: int.MaxValue).Items.Count != 0)
            throw new Exception("Offset failed");
        string? packPath = Environment.GetEnvironmentVariable("WLA_TEST_VISUAL_PACK");
        if (packPath is not null)
            _ = VisualBindings.Query(output, DataPack.LoadSupported(packPath));
        Expect<InvalidDataException>(() => VisualBindings.Build(game, config, output));
        File.AppendAllText(output, " ");
        Expect<InvalidDataException>(() => VisualBindings.Query(output, null));
        Console.WriteLine("Visual binding checks passed");
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
}
