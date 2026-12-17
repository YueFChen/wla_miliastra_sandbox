using System.IO;
using System.Text.Json;
internal static class EditorProfile
{
    // The portable updater invokes the same versioned assembly as the startup hook.
    public static int Main(string[] args) => args is ["--check-editor", var dll, var profile]
        ? Check(dll, profile) : 2;
    private static int Check(string dll, string profile)
    {
        if (!File.ReadAllBytes(profile).AsSpan().SequenceEqual(ProfileBytes))
            return 1;
        return EditorCompatibility.Check(dll, profile, requireCoordinateExtent: true);
    }
    private static readonly byte[] ProfileBytes = ReadProfile();
    private static byte[] ReadProfile()
    {
        using var stream = typeof(EditorProfile).Assembly.GetManifestResourceStream("Canvas.editor-profile.json") ?? throw new InvalidDataException("Missing embedded profile");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
    private static readonly Dictionary<string, string> Values = JsonSerializer.Deserialize<Dictionary<string, string>>(
        ProfileBytes)!;
    internal static string Get(string key) => Values[key];
    internal static object? Graph(object? canvas)
    {
        if (canvas == null)
            return null;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        return canvas.GetType().GetField(Get("graphField"), flags)?.GetValue(canvas)
            ?? canvas.GetType().GetField(Get("compoundGraphField"), flags)?.GetValue(canvas);
    }
}
