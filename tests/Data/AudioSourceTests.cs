using System.Buffers.Binary;
using System.Security.Cryptography;
using Miliastra.Assets;

internal static class AudioSourceTests
{
    internal static void Check()
    {
        string path = Path.Combine(Path.GetTempPath(), "wla-audio-" + Guid.NewGuid().ToString("N") + ".pck");
        try
        {
            byte[] record = new byte[28];
            "RIFF"u8.CopyTo(record);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(4), 20);
            "WAVEfmt "u8.CopyTo(record.AsSpan(8));
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(16), 8);
            byte[] nested = new byte[56];
            record.CopyTo(nested, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(nested.AsSpan(4), 48);
            record.CopyTo(nested, 28);
            byte[] truncated = record[..24];
            using (var output = File.Create(path))
            {
                output.Write(new byte[(1 << 20) - 7]);
                output.Write(record);
                output.Write(nested);
                output.Write(truncated);
            }
            var hashes = new List<string>();
            int count = AudioSourceAudit.Scan(path, true, hashes.Add);
            string expected = Convert.ToHexStringLower(SHA256.HashData(record));
            if (count != 3 || hashes.Count != 3 || hashes.Count(x => x == expected) != 2 || !hashes.Contains(Convert.ToHexStringLower(SHA256.HashData(nested))))
                throw new Exception("Audio RIFF scanning failed");
        }
        finally { File.Delete(path); }
        var music = new HashSet<string>();
        var matches = new Dictionary<string, int> { ["same"] = 0 };
        AudioSourceAudit.CountHash(true, "same", music, matches);
        if (matches["same"] != 0 || !music.Contains("same"))
            throw new Exception("Music counted as SFX");
        AudioSourceAudit.CountHash(false, "same", music, matches);
        if (matches["same"] != 1)
            throw new Exception("SFX match missed");
        string directory = Path.Combine(Path.GetTempPath(), "wla-packages-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            void Touch(string name) => File.WriteAllBytes(Path.Combine(directory, name), []);
            void Reject()
            {
                try
                {
                    AudioSourceAudit.SelectPackages(directory);
                    throw new Exception("Incomplete package set accepted");
                }
                catch (InvalidDataException) { }
            }
            Touch("BeydBanks0.pck");
            Touch("BeydMusic0.pck");
            Reject();
            Touch("BeydStreamed0.pck");
            Touch("BeydBanks2.pck");
            Reject();
            Touch("BeydBanks1.pck");
            Touch("BeydBanks_extra.pck");
            if (AudioSourceAudit.SelectPackages(directory).Length != 5)
                throw new Exception("Package selection failed");
            Touch("BeydBanks01.pck");
            Reject();
        }
        finally { Directory.Delete(directory, true); }
        string? root = Environment.GetEnvironmentVariable("WLA_TEST_AUDIO_GAME");
        if (!string.IsNullOrWhiteSpace(root))
        {
            var actual = AudioSourceAudit.Inspect(root, Environment.GetEnvironmentVariable("WLA_TEST_SFX"));
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(actual));
            if (actual.Files == 0 || actual.MusicMedia == 0)
                throw new Exception("Empty audio audit");
        }
        Console.WriteLine("Audio source checks passed");
    }
}
