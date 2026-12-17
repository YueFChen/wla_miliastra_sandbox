internal static class SignalPolicy
{
    internal static string CheckedName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl))
            throw new InvalidDataException("信号及参数名不能为空或包含控制字符");
        return name;
    }
}
