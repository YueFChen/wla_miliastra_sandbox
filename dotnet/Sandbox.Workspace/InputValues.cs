using System.Security.Cryptography;
using System.Text.Json.Nodes;
internal static class InputValues
{
    internal static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? throw new InvalidDataException("Missing " + name);
    internal static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
