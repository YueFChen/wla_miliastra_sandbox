using Miliastra.Assets;
using Miliastra.Data;

public static class AudioBindingTests
{
    public static void Run()
    {
        if (AudioBindings.EventId("Play_Beyd_Sfx_Lib_Amb_Earthquake") != AudioBindings.EventId("play_beyd_sfx_lib_amb_earthquake"))
            throw new Exception("Event hash must use lowercase ASCII");
        if (AudioBindings.EventId("hello") != 0xb6fa7167u)
            throw new Exception("Wrong FNV-1 event hash");
        try
        {
            AudioBindings.EventId("é");
            throw new Exception("Non ASCII event accepted");
        }
        catch (InvalidDataException) { }
        try
        {
            AudioBindings.Query("relative.json", null);
            throw new Exception("Relative index accepted");
        }
        catch (InvalidDataException) { }
        try
        {
            AudioBindings.Query("relative.json", null, status: "unknown");
            throw new Exception("Invalid status accepted");
        }
        catch (ArgumentException) { }
        var media = new NativeAudioMedia(1, "BeydBanks0.pck", 10, 20, 0, new string('a', 64), "bank", 2, 3, null);
        var other = media with
        {
            Offset = 40,
            MediaId = 4
        };
        if (AudioBindings.Classify("sfx", true, false, [media]) != "bound" ||
            AudioBindings.Classify("sfx", true, false, [media, other]) != "ambiguous" ||
            AudioBindings.Classify("sfx", false, false, [media]) != "unresolved" ||
            AudioBindings.Classify("music", true, false, [media]) != "unresolved" ||
            AudioBindings.Classify("sfx", true, true, [media]) != "unresolved" ||
            AudioBindings.Classify("sfx", true, false, []) != "unresolved")
            throw new Exception("Binding status classification failed");
        string? game = Environment.GetEnvironmentVariable("WLA_TEST_BINDINGS_GAME");
        if (string.IsNullOrWhiteSpace(game))
            return;
        string excel = Environment.GetEnvironmentVariable("WLA_TEST_BINDINGS_EXCEL") ?? throw new Exception("Missing table path");
        string temp = Environment.GetEnvironmentVariable("WLA_TEST_BINDINGS_DIR") ?? throw new Exception("Missing test directory");
        Directory.CreateDirectory(temp);
        string output = Path.Combine(temp, "binding-" + Guid.NewGuid().ToString("N") + ".json");
        var built = AudioBindings.Build(game, excel, output);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(built));
        if (built.IndexSha256 != SupportedProfile.AudioIndexSha256)
            throw new Exception("Index fingerprint differs from supported profile");
        var result = AudioBindings.Query(output, null, type: "sfx", query: "10001");
        if (result.Items.Count == 0 || result.Items[0].Id != "10001" || result.Items[0].Type != "sfx" || result.Items[0].EventName != "Play_Beyd_Sfx_Lib_Amb_Earthquake")
            throw new Exception("Exact ID query failed");
        var empty = AudioBindings.Query(output, null, status: "unresolved", offset: int.MaxValue);
        if (empty.Items.Count != 0)
            throw new Exception("Offset failed");
        string? packPath = Environment.GetEnvironmentVariable("WLA_TEST_BINDINGS_PACK");
        if (packPath is not null && AudioBindings.Query(output, DataPack.LoadSupported(packPath), type: "sfx", query: "10001").Items[0].Name is null)
            throw new Exception("Data pack enrichment failed");
        File.AppendAllText(output, " ");
        try
        {
            AudioBindings.Query(output, null);
            throw new Exception("Modified index accepted");
        }
        catch (InvalidDataException) { }
        Console.WriteLine("Audio binding checks passed");
    }
}
