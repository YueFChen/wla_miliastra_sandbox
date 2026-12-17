using Miliastra.Assets;

namespace Sandbox.Application;

internal static class AssetSources
{
    internal static (Dictionary<string, string> Roots, List<string> Warnings) Read(string home)
    {
        var result = AssetSourceConfig.Read(Path.Combine(home, "asset-sources.json"));
        return (result.Roots, result.Warnings);
    }
}
