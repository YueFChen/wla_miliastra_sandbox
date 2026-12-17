namespace Miliastra.Domain;
/// <summary>A type-qualified resource identifier; numeric IDs from different domains are distinct.</summary>
public readonly record struct ResourceKey(string Type, ulong Id);
