using System.Security.Cryptography;
using System.Text;
using Miliastra.Assets;

internal static class VisualPreviewTests
{
    public static void Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "visual-preview-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string editor = Path.Combine(dir, "editor"), image = Path.Combine(dir, "image"), effect = Path.Combine(dir, "effect");
            Directory.CreateDirectory(Path.Combine(editor, "assets.bin", "ART"));
            Directory.CreateDirectory(Path.Combine(image, "catalogs"));
            Directory.CreateDirectory(Path.Combine(effect, "catalogs"));
            byte[] bytes = Encoding.ASCII.GetBytes("abc");
            File.WriteAllBytes(Path.Combine(editor, "assets.bin", "ART", "x.png"), bytes);
            File.WriteAllBytes(Path.Combine(image, "x.png"), bytes);
            File.WriteAllBytes(Path.Combine(effect, "x.png"), bytes);
            string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            File.WriteAllText(Path.Combine(editor, "image-manifest.csv"), "Package,PackagePath,LibraryPath,Bytes,CRC32\nassets.bin,ART/x.png,assets.bin/ART/x.png,3,891568578\nassets.bin,ART/dupe.png,assets.bin/ART/dupe.png,3,891568578\nassets.bin,ART/dupe.png,assets.bin/ART/dupe.png,3,891568578\n");
            File.WriteAllText(Path.Combine(image, "catalogs", "images.json"), $$"""{"entries":[{"id":1,"name":"square","preview":{"path":"x.png"},"files":[{"path":"x.png","sha256":"{{hash}}"}]},{"id":2,"preview":{"path":"../x.png"},"files":[{"path":"../x.png","sha256":"{{hash}}"}]}]}""");
            File.WriteAllText(Path.Combine(effect, "catalogs", "effects.json"), $$"""{"entries":[{"id":3,"attributes":{"asset_resource_id":7},"preview":{"path":"x.png"},"files":[{"path":"x.png","sha256":"{{hash}}"}]}]}""");
            var roots = new Dictionary<string, string> { ["editor_images"] = editor, ["image"] = image, ["ui_effect"] = effect };
            var input = new[] { new VisualPreviewInput("icon", "1", null, "ART/x"), new("image", "1", "1", null), new("ui_effect", "3", "7", null) };
            Check(VisualPreviews.Inspect(roots, input).All(x => x.State == "listed" && x.Sha256 is null), "listed");
            var verified = VisualPreviews.Inspect(roots, input, true);
            Check(verified.All(x => x.State == "verified" && x.Sha256 == hash), "verified");
            Check(verified.Select(x => x.Source).SequenceEqual(new[] { "editorExport", "imageCatalog", "uiEffectCatalog" }), "source");
            Check(VisualPreviews.Inspect(roots, new[] { new VisualPreviewInput("object", "1", null, null), new("icon", "2", null, "ART/no"), new("icon", "3", null, "../x"), new("icon", "4", null, "ART/dupe"), new("image", "1", "9", null), new("image", "2", "2", null), new("ui_effect", "3", "8", null) }).Select(x => x.State).SequenceEqual(new[] { "notApplicable", "missing", "mismatch", "mismatch", "mismatch", "mismatch", "mismatch" }), "states");
            Check(VisualPreviews.Inspect(new Dictionary<string, string>(), input).All(x => x.State == "notConfigured"), "not configured");
            string link = Path.Combine(editor, "assets.bin", "linked");
            bool linked = false;
            try
            {
                Directory.CreateSymbolicLink(link, image);
                linked = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { }
            if (linked)
            {
                File.AppendAllText(Path.Combine(editor, "image-manifest.csv"), "assets.bin,linked/x.png,assets.bin/linked/x.png,3,891568578\n");
                var linkedInput = new[] { new VisualPreviewInput("icon", "link", null, "linked/x") };
                Check(VisualPreviews.Inspect(roots, linkedInput)[0].State == "unavailable" && VisualPreviews.Inspect(roots, linkedInput, true)[0].State == "unavailable", "linked path");
                Directory.Delete(link);
            }
            File.WriteAllText(Path.Combine(editor, "assets.bin", "ART", "x.png"), "wrong");
            File.WriteAllText(Path.Combine(image, "x.png"), "wrong");
            Check(VisualPreviews.Inspect(roots, input, true).Select(x => x.State).SequenceEqual(new[] { "mismatch", "mismatch", "verified" }), "digest mismatch");
            File.Delete(Path.Combine(effect, "x.png"));
            Check(VisualPreviews.Inspect(roots, input, true)[2].State == "missing", "missing file");
            File.WriteAllText(Path.Combine(effect, "catalogs", "effects.json"), "bad json");
            Check(VisualPreviews.Inspect(roots, input, true)[2].State == "unavailable", "bad catalog");
            Console.WriteLine("VisualPreviewTests passed");
        }
        finally { Directory.Delete(dir, true); }
    }
    private static void Check(bool condition, string name)
    {
        if (!condition)
            throw new Exception("Visual previews: " + name);
    }
}
