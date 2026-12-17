using Miliastra.Data;
internal static class SessionData
{
    internal static readonly DataPack Pack = Load();
    private static DataPack Load()
    {
        string home = Environment.GetEnvironmentVariable("WLA_SANDBOX_HOME") ?? throw new InvalidDataException("WLA_SANDBOX_HOME is required");
        var pack = DataPack.LoadSupported(Path.Combine(home, "data", "current"));
        if (pack.Version != "7.3.0.49816948")
            throw new InvalidDataException("Unsupported data version: " + pack.Version);
        return pack;
    }
    internal static byte[] Get(string name) => Pack.Files[name];
}
