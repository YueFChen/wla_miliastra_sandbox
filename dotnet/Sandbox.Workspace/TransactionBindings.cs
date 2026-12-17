using System.Text.Json.Nodes;

// Resolves references only within one transaction and clones values before edits.
internal sealed class TransactionBindings
{
    private readonly Dictionary<string, JsonObject> values = new(StringComparer.Ordinal);

    internal JsonNode Resolve(JsonNode value)
    {
        if (value is JsonObject reference && reference.Count == 1 && reference["$ref"] is JsonValue path)
        {
            var parts = path.ToString().Split('.', 2);
            if (parts.Length != 2 || !values.TryGetValue(parts[0], out var result) || result[parts[1]] is not JsonNode bound)
                throw new InvalidDataException("Unknown transaction reference: " + path);
            return bound.DeepClone();
        }
        if (value is JsonObject map)
        {
            var copy = new JsonObject();
            foreach (var (key, item) in map)
                copy[key] = item is null ? null : Resolve(item);
            return copy;
        }
        return value is JsonArray array
            ? new JsonArray(array.Select(item => item is null ? null : Resolve(item)).ToArray())
            : value.DeepClone();
    }
    internal void Add(string name, JsonObject result) => values.Add(name, result);
}
