using System.Text.Json;

namespace Miliastra.Data;

public static class SupportedProfile
{
    private static readonly JsonElement Profile = Read();
    public static string Version => Get("dataVersion");
    public static string EditorSourceSha256 => Get("editorSourceSha256");
    public static string PackSha256 => Get("dataPackSha256");
    public static string HistoryPackSha256 => Get("historyPackSha256");
    public static bool Supports(string version, string hash) => version == Version &&
        (hash == PackSha256 || hash == HistoryPackSha256);
    public static string VisualConfigCommit => Get("visualConfigCommit");
    public static string VisualIndexSha256 => Get("visualIndexSha256");
    public static IReadOnlyDictionary<string, string> VisualTableSha256 => Profile.GetProperty("visualTableSha256").EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString() ?? throw new InvalidDataException("Invalid visual table hash"), StringComparer.Ordinal);
    public static string AudioConfigCommit => Get("audioConfigCommit");
    public static string AudioSourceSha256 => Get("audioSourceSha256");
    public static string AudioSfxTableSha256 => Get("audioSfxTableSha256");
    public static string AudioMusicTableSha256 => Get("audioMusicTableSha256");
    public static string AudioIndexSha256 => Get("audioIndexSha256");
    public static string EditorDllMd5 => Get("editorDllMd5");
    /// <summary>Compare the complete JSON value; formatting and a UTF-8 BOM are immaterial.</summary>
    public static bool Matches(byte[] candidate)
    {
        try
        {
            using var input = new MemoryStream(candidate);
            using var reader = new StreamReader(input, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            using var doc = JsonDocument.Parse(reader.ReadToEnd());
            return JsonElement.DeepEquals(Profile, doc.RootElement);
        }
        catch (JsonException) { return false; }
    }
    private static string Get(string name) => Profile.GetProperty(name).GetString()
        ?? throw new InvalidDataException("Invalid embedded profile: " + name);
    private static JsonElement Read()
    {
        using var stream = typeof(SupportedProfile).Assembly.GetManifestResourceStream("Miliastra.Data.editor-profile.json")
            ?? throw new InvalidDataException("Missing embedded profile");
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        using var doc = JsonDocument.Parse(reader.ReadToEnd());
        return doc.RootElement.Clone();
    }
}
