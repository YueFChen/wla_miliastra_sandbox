internal static class GraphIdentity
{
    internal static bool IsServerFamily(ulong family) => family is 20000 or 20003 or 20004 or 20005;
    internal static (ulong Family, ulong Id) FromRecord(byte[] record)
    {
        byte[] key = Wire.One(Wire.One(record, 1), 1);
        return (Proto.Number(key, 2), Wire.Num(key, 5));
    }
}
