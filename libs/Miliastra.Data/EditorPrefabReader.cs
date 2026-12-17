namespace Miliastra.Data;

internal static class EditorPrefabReader
{
    private const string PrefabDir = "Resource/Json/Beyond/Official/OfficialPrefab/";

    public static IReadOnlyDictionary<long, EditorPrefab> Read(Dictionary<string, byte[]> files)
    {
        var result = new Dictionary<long, EditorPrefab>();
        foreach (var file in files.Where(x => x.Key.StartsWith(PrefabDir, StringComparison.OrdinalIgnoreCase)))
        {
            var prefab = ReadPrefab(file.Value);
            if (prefab.Id == 0 || !result.TryAdd(prefab.Id, prefab))
                throw new InvalidDataException("Invalid or duplicate prefab");
        }
        return result;
    }

    private static EditorPrefab ReadPrefab(byte[] body)
    {
        var fields = Proto.Read(body);
        var id = checked((long)Proto.Number(fields, 1));
        var data = Proto.Read(Proto.Bodies(fields, 2).Single());
        var kind = checked((int)Proto.Number(data, 1));
        return new EditorPrefab(id, kind, ReadModel(data, kind), body);
    }

    private static long? ReadModel(List<Field> data, int kind)
    {
        if (kind is not (1402 or 1405))
            return null;
        var first = Proto.Bodies(data, kind == 1402 ? 22 : 25).Single();
        var second = Proto.Bodies(Proto.Read(first), 1).Single();
        var value = Proto.Number(Proto.Read(second), 1);
        return value == 0 ? null : checked((long)value);
    }
}
