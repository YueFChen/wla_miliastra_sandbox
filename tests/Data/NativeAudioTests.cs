using System.Security.Cryptography;
using System.Text;
using Miliastra.Assets;

internal static class NativeAudioTests
{
    internal static void Check()
    {
        string root = Path.Combine(Path.GetTempPath(), "wla-native-audio-" + Guid.NewGuid().ToString("N"));
        string dir = Path.Combine(root, "YuanShen_Data", "StreamingAssets", "AudioAssets", "BeyondUGC");
        Directory.CreateDirectory(dir);
        try
        {
            byte[] wem = new byte[28];
            "RIFF"u8.CopyTo(wem);
            BitConverter.GetBytes(20u).CopyTo(wem, 4);
            "WAVEfmt "u8.CopyTo(wem.AsSpan(8));
            BitConverter.GetBytes(8u).CopyTo(wem, 16);
            byte[] sound = Object(2, w => { w.Write(30u); w.Write(0x20001u); w.Write((byte)0); w.Write(40u); w.Write(new byte[31]); });
            byte[] action = Object(3, w => { w.Write(20u); w.Write((byte)3); w.Write((byte)4); w.Write(30u); });
            byte[] evt = Object(4, w => { w.Write(10u); w.Write((byte)1); w.Write(20u); });
            byte[] unsupported = Object(10, w => w.Write(50u));
            byte[] segmentBody = new byte[199];
            BitConverter.GetBytes(60u).CopyTo(segmentBody, 0);
            BitConverter.GetBytes(1u).CopyTo(segmentBody, 120);
            BitConverter.GetBytes(70u).CopyTo(segmentBody, 124);
            byte[] trackBody = new byte[110];
            BitConverter.GetBytes(70u).CopyTo(trackBody, 0);
            BitConverter.GetBytes(1u).CopyTo(trackBody, 5);
            BitConverter.GetBytes(0x20001u).CopyTo(trackBody, 9);
            trackBody[13] = 2;
            BitConverter.GetBytes(41u).CopyTo(trackBody, 14);
            BitConverter.GetBytes(1u).CopyTo(trackBody, 23);
            BitConverter.GetBytes(41u).CopyTo(trackBody, 31);
            BitConverter.GetBytes(60u).CopyTo(trackBody, 86);
            byte[] segment = Object(10, w => w.Write(segmentBody));
            byte[] track = Object(11, w => w.Write(trackBody));
            byte[] musicAction = Object(3, w => { w.Write(22u); w.Write((byte)3); w.Write((byte)4); w.Write(60u); });
            byte[] musicEvent = Object(4, w => { w.Write(12u); w.Write((byte)1); w.Write(22u); });
            byte[] badSegmentBody = (byte[])segmentBody.Clone();
            BitConverter.GetBytes(61u).CopyTo(badSegmentBody, 0);
            byte[] badSegment = Object(10, w => w.Write(badSegmentBody));
            byte[] badMusicAction = Object(3, w => { w.Write(23u); w.Write((byte)3); w.Write((byte)4); w.Write(61u); });
            byte[] badMusicEvent = Object(4, w => { w.Write(13u); w.Write((byte)1); w.Write(23u); });
            byte[] action2 = Object(3, w => { w.Write(21u); w.Write((byte)3); w.Write((byte)4); w.Write(50u); });
            byte[] event2 = Object(4, w => { w.Write(11u); w.Write((byte)1); w.Write(21u); });
            byte[] bank = Bytes(w =>
            {
                Chunk(w, "BKHD", Bytes(x => x.Write(134u)));
                Chunk(w, "HIRC", Bytes(x => { x.Write(13u); foreach (var b in new[] { sound, action, evt, unsupported, action2, event2, segment, track, musicAction, musicEvent, badSegment, badMusicAction, badMusicEvent }) x.Write(b); }));
            });
            string bankPath = Path.Combine(dir, "BeydBanks0.pck");
            File.WriteAllBytes(bankPath, Package(100, bank, true));
            string streamPath = Path.Combine(dir, "BeydStreamed0.pck");
            File.WriteAllBytes(streamPath, Package(40, wem, false));
            File.WriteAllBytes(Path.Combine(dir, "BeydMusic0.pck"), Package(41, wem, false));
            var index = NativeAudioIndex.Load(root);
            var result = index.FindEvent(10);
            if (!result.IsComplete || result.Media.Count != 1)
                throw new Exception("Direct sound resolution failed");
            var media = result.Media[0];
            if (media.MediaId != 40 || media.ActionId != 20 || media.SoundId != 30 || media.Package != "BeydStreamed0.pck" || media.Sha256 != Convert.ToHexStringLower(SHA256.HashData(wem)))
                throw new Exception("Incorrect media evidence");
            var music = index.FindEvent(12);
            if (!music.IsComplete || music.Media.Count != 1 || music.Media[0].TrackId != 70 || music.Media[0].SoundId != null || music.Media[0].Package != "BeydMusic0.pck")
                throw new Exception("Music graph resolution failed");
            var wrongParent = index.FindEvent(13);
            if (wrongParent.IsComplete || wrongParent.Media.Count != 0)
                throw new Exception("Mismatched music parent accepted");
            if (index.FindEvent(11).IsComplete || index.FindEvent(999).IsComplete)
                throw new Exception("Unsupported or missing graph marked complete");
            using (var f = new FileStream(streamPath, FileMode.Append, FileAccess.Write))
                f.WriteByte(0);
            try
            {
                index.FindEvent(10);
                throw new Exception("Changed package accepted");
            }
            catch (InvalidDataException) { }
            foreach (int position in new[] { 0, 4, 8 })
            {
                byte[] invalid = (byte[])wem.Clone();
                invalid[position] ^= 1;
                File.WriteAllBytes(streamPath, Package(40, invalid, false));
                var invalidIndex = NativeAudioIndex.Load(root);
                try
                {
                    invalidIndex.FindEvent(10);
                    throw new Exception("Invalid RIFF/WAVE header accepted");
                }
                catch (InvalidDataException) { }
            }
            File.WriteAllBytes(streamPath, Package(40, new byte[8], false));
            var shortIndex = NativeAudioIndex.Load(root);
            try
            {
                shortIndex.FindEvent(10);
                throw new Exception("Short media header accepted");
            }
            catch (InvalidDataException) { }
            byte[] bad = Package(100, bank, true);
            BitConverter.GetBytes(uint.MaxValue).CopyTo(bad, 48);
            File.WriteAllBytes(bankPath, bad);
            try
            {
                NativeAudioIndex.Load(root);
                throw new Exception("Invalid extent accepted");
            }
            catch (InvalidDataException) { }
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("Native audio index checks passed");
    }
    private static byte[] Bytes(Action<BinaryWriter> action)
    {
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m, Encoding.UTF8, true);
        action(w);
        w.Flush();
        return m.ToArray();
    }
    private static byte[] Object(byte type, Action<BinaryWriter> action)
    {
        byte[] b = Bytes(action);
        return Bytes(w => { w.Write(type); w.Write((uint)b.Length); w.Write(b); });
    }
    private static void Chunk(BinaryWriter w, string tag, byte[] data)
    {
        w.Write(Encoding.ASCII.GetBytes(tag));
        w.Write((uint)data.Length);
        w.Write(data);
    }
    private static byte[] Package(uint id, byte[] data, bool bank)
    {
        byte[] table = Bytes(w => { w.Write(1u); w.Write(id); w.Write(1u); w.Write((uint)data.Length); w.Write(64u); w.Write(0u); });
        return Bytes(w => { w.Write("AKPK"u8); w.Write(56u); w.Write(1u); w.Write(4u); w.Write(bank ? 24u : 4u); w.Write(bank ? 4u : 24u); w.Write(4u); w.Write(0u); if (bank) w.Write(table); else w.Write(0u); if (!bank) w.Write(table); else w.Write(0u); w.Write(0u); w.Write(data); });
    }
}
