using System.Text.Json;
using Miliastra.Assets;
using Miliastra.Data;

internal static class AssetSearchTests
{
    internal static void Check(DataPack pack)
    {
        var search = new AssetSearch(pack);
        var none = new Dictionary<string, string>();
        var nativeSfx = pack.Records.First(x => x.Type == "sfx");
        var nativeMusic = pack.Records.First(x => x.Type == "music");
        var nativeIcon = pack.Records.First(x => x.Type == "icon");
        var plain = search.SearchCatalog("sfx", nativeSfx.Id, 100, none);
        if (plain.Warnings.Count != 0 || !plain.Items.Any(x => x.Id == nativeSfx.Id && x.Source == "Native" && !x.LocalOnly))
            throw new Exception("Authoritative search without local catalogs failed");
        var last = pack.Records.Last(x => x.Type == "sfx");
        if (!search.SearchCatalog("sfx", last.Id, 1000, none).Items.Any(x => x.Id == last.Id))
            throw new Exception("Resources after first page disappeared");

        string temp = Path.Combine(Path.GetTempPath(), "wla-assets-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string sfx = Path.Combine(temp, "sfx");
            string music = Path.Combine(temp, "music");
            string images = Path.Combine(temp, "images");
            Directory.CreateDirectory(sfx);
            Directory.CreateDirectory(Path.Combine(music, "catalogs"));
            Directory.CreateDirectory(Path.Combine(images, "catalogs"));
            Write(Path.Combine(sfx, "catalog.json"), new
            {
                entries = new object[] {
                new { id = nativeSfx.Id, name = "local-sfx-name", category = "local-sfx-category", audio_file = "audio/test.wav", tags = new[] { "rare-sfx-tag" } },
                new { id = "9999999999999", name = "local-only-sound", category = "local", audio_file = "audio/other.wav" }
            }
            });
            Write(Path.Combine(music, "catalogs", "music.json"), new
            {
                entries = new[] {
                new { id = nativeMusic.Id, name = "local-music-name", category = "local-music-category", tags = new[] { "rare-music-tag" } }
            }
            });
            Write(Path.Combine(images, "catalogs", "images.json"), new
            {
                entries = new[] {
                new { id = nativeIcon.Id, name = "local-image", category = "local-image-category", tags = new[] { "rare-image-tag" }, preview = new { path = "assets/image.png" } }
            }
            });
            var roots = new Dictionary<string, string> { ["sfx"] = sfx, ["music"] = music, ["image"] = images };
            var enriched = search.SearchCatalog("sfx", "rare-sfx-tag", 10, roots).Items.Single();
            if (enriched.Id != nativeSfx.Id || enriched.Name != nativeSfx.Name || enriched.Category != nativeSfx.Category ||
                enriched.Source != "Native" || enriched.LocalOnly || enriched.LocalName != "local-sfx-name" || !enriched.HasPreview)
                throw new Exception("Audio metadata overwritten or enrichment missing");
            if (!search.SearchCatalog("music", "local-music-category", 10, roots).Items.Any(x => x.Id == nativeMusic.Id && x.Name == nativeMusic.Name && x.LocalTags!.Contains("rare-music-tag")))
                throw new Exception("Music local category and tags unavailable");
            if (!search.SearchCatalog("sfx", "local-only-sound", 10, roots).Items.Any(x => x.Source == "Local" && x.LocalOnly))
                throw new Exception("Local-only item not distinguished");
            var image = search.SearchCatalog("image", "rare-image-tag", 10, roots).Items.Single();
            var icon = search.SearchCatalog("icon", nativeIcon.Id, 100, roots).Items.Single(x => x.Id == nativeIcon.Id);
            if (image.Id != icon.Id || image.Source != "Local" || !image.LocalOnly || !image.HasPreview || icon.Source != "Native" || icon.HasPreview)
                throw new Exception("Image and icon domains merged");
            var audit = AssetCoverage.Audit(pack, roots, true);
            var sfxAudit = audit.Summary.Single(x => x.Type == "sfx");
            if (sfxAudit.NameChanged != 1 || sfxAudit.LocalOnly != 1 || sfxAudit.MissingLocal != pack.Records.Count(x => x.Type == "sfx") - 1)
                throw new Exception("Coverage comparison failed");
            if (audit.Items.Single(x => x.Type == "sfx" && x.Id == nativeSfx.Id).PreviewStatus != "unverifiable")
                throw new Exception("Undigested preview should be unverifiable");
            if (audit.Summary.Single(x => x.Type == "image").LocalOnly != 1)
                throw new Exception("Image and icon audit domains merged");
            if (search.SearchCatalog("sfx", nativeSfx.Id, 100, roots).Items.First().Id != nativeSfx.Id)
                throw new Exception("Exact ID must rank first");
            Directory.CreateDirectory(Path.Combine(sfx, "audio"));
            File.WriteAllText(Path.Combine(sfx, "audio", "test.wav"), "preview");
            string digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("preview")));
            Write(Path.Combine(sfx, "catalog.json"), new
            {
                entries = new[] { new { id = nativeSfx.Id, name = nativeSfx.Name, audio_file = "audio/test.wav", wav_sha256 = digest } }
            });
            if (AssetCoverage.Audit(pack, roots, true).Items.Single(x => x.Type == "sfx" && x.Id == nativeSfx.Id).PreviewStatus != "verified")
                throw new Exception("Preview validation failed");
            File.WriteAllText(Path.Combine(sfx, "audio", "test.wav"), "changed");
            if (AssetCoverage.Audit(pack, roots, true).Items.Single(x => x.Type == "sfx" && x.Id == nativeSfx.Id).PreviewStatus != "hashMismatch")
                throw new Exception("Preview hash mismatch missed");
            File.Delete(Path.Combine(sfx, "audio", "test.wav"));
            if (AssetCoverage.Audit(pack, roots, true).Items.Single(x => x.Type == "sfx" && x.Id == nativeSfx.Id).PreviewStatus != "missingFile")
                throw new Exception("Missing preview missed");
            Write(Path.Combine(sfx, "catalog.json"), new
            {
                entries = new[] { new { id = nativeSfx.Id, name = nativeSfx.Name, audio_file = "../outside.wav", wav_sha256 = digest } }
            });
            if (AssetCoverage.Audit(pack, roots, true).Items.Single(x => x.Type == "sfx" && x.Id == nativeSfx.Id).PreviewStatus != "unverifiable")
                throw new Exception("Escaping preview accepted");
            string config = Path.Combine(temp, "sources.json");
            File.WriteAllText(config, "{broken");
            if (AssetSourceConfig.Read(config).Warnings.Count == 0)
                throw new Exception("Malformed config accepted");
            Write(config, new
            {
                unknown = "x",
                sfx = "relative"
            });
            var badConfig = AssetSourceConfig.Read(config);
            if (badConfig.Warnings.Count != 2 || badConfig.Roots.Count != 0)
                throw new Exception("Invalid roots or types accepted");
            try
            {
                string link = Path.Combine(temp, "linked");
                Directory.CreateSymbolicLink(link, sfx);
                Write(config, new
                {
                    sfx = link
                });
                if (AssetSourceConfig.Read(config).Roots.Count != 0)
                    throw new Exception("Linked root accepted");
                Directory.Delete(link);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { Console.WriteLine("Link test skipped: privilege unavailable"); }
            File.WriteAllText(Path.Combine(sfx, "catalog.json"), "{broken");
            var damaged = search.SearchCatalog("sfx", nativeSfx.Id, 100, roots);
            if (damaged.Warnings.Count != 1 || !damaged.Items.Any(x => x.Id == nativeSfx.Id && x.Name == nativeSfx.Name && x.Source == "Native"))
                throw new Exception("Damaged local catalog broke native search");
            try
            {
                search.SearchCatalog(null, null, 0, roots);
                throw new Exception("Invalid search limit accepted");
            }
            catch (ArgumentOutOfRangeException) { }
        }
        finally { Directory.Delete(temp, true); }
        Console.WriteLine("Enriched asset searches passed");
    }
    private static void Write<T>(string path, T data) => File.WriteAllText(path, JsonSerializer.Serialize(data));
}
