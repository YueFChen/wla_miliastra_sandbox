using System.Xml.Linq;

internal static class ArchitectureTests
{
    internal static void Check()
    {
        string root = FindRoot();
        string expectedVersion = typeof(Miliastra.Data.DataPack).Assembly.GetName().Version!.ToString(3);
        foreach (string file in new[] { "package.json", "ui/package.json", "package/manifest.json" })
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, file)));
            if (document.RootElement.GetProperty("version").GetString() != expectedVersion)
                throw new Exception($"Version in {file} differs from {expectedVersion}");
        }
        string[] manifest = File.ReadAllLines(Path.Combine(root, "Cargo.toml"));
        string? rustVersion = manifest.SkipWhile(x => x.Trim() != "[package]").Skip(1)
            .TakeWhile(x => !x.StartsWith('[')).FirstOrDefault(x => x.StartsWith("version = "));
        if (rustVersion != $"version = \"{expectedVersion}\"")
            throw new Exception("Cargo package version differs from " + expectedVersion);
        if (!Miliastra.Data.SupportedProfile.Matches(File.ReadAllBytes(Path.Combine(root, "profiles", "cn.json"))))
            throw new Exception("Embedded profile differs from profiles/cn.json");
        var allowed = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["libs/Miliastra.Formats/Miliastra.Formats.csproj"] = [],
            ["libs/Miliastra.Domain/Miliastra.Domain.csproj"] = [],
            ["libs/Miliastra.Data/Miliastra.Data.csproj"] = ["libs/Miliastra.Formats/Miliastra.Formats.csproj"],
            ["libs/Miliastra.Assets/Miliastra.Assets.csproj"] = ["libs/Miliastra.Data/Miliastra.Data.csproj"],
            ["dotnet/Sandbox.Workspace/Sandbox.Workspace.csproj"] = ["libs/Miliastra.Data/Miliastra.Data.csproj", "libs/Miliastra.Domain/Miliastra.Domain.csproj", "libs/Miliastra.Formats/Miliastra.Formats.csproj"],
            ["dotnet/Sandbox.Diagnostics/Sandbox.Diagnostics.csproj"] = ["dotnet/Sandbox.Workspace/Sandbox.Workspace.csproj", "libs/Miliastra.Formats/Miliastra.Formats.csproj"]
        };
        foreach (var (project, expected) in allowed)
        {
            string file = Path.Combine(root, project.Replace('/', Path.DirectorySeparatorChar));
            var xml = XDocument.Load(file);
            string? target = xml.Descendants("TargetFramework").SingleOrDefault()?.Value;
            if (target != "net10.0" || xml.Descendants("UseWPF").Any(x => x.Value.Equals("true", StringComparison.OrdinalIgnoreCase)) ||
                xml.Descendants("FrameworkReference").Any(x => (string?)x.Attribute("Include") is string name && name.Contains("WindowsDesktop", StringComparison.OrdinalIgnoreCase)))
                throw new Exception($"UI dependency in {project}");
            var references = xml.Descendants("ProjectReference").Select(item =>
            {
                string include = (string?)item.Attribute("Include") ?? throw new Exception("Missing project reference");
                string resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, include));
                return Path.GetRelativePath(root, resolved).Replace('\\', '/');
            }).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (!references.SequenceEqual(expected.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase))
                throw new Exception($"Unexpected project dependency in {project}: {string.Join(", ", references)}");
            if (xml.Descendants("PackageReference").Any())
                throw new Exception($"Unexpected package dependency in {project}");
            var includes = xml.Descendants("Compile").Select(x => (string?)x.Attribute("Include")).Where(x => x is not null).Select(x => x!.Replace('\\', '/')).ToArray();
            if (includes.Length != 0)
                throw new Exception($"Unexpected linked source in {project}");
            var projectDir = Path.GetDirectoryName(file)!;
            foreach (var source in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories)
                .Where(x => !Path.GetRelativePath(projectDir, x).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj")))
            {
                foreach (string line in File.ReadLines(source))
                {
                    string trimmed = line.TrimStart();
                    if (trimmed.StartsWith("using System.Windows;", StringComparison.Ordinal) ||
                        trimmed.StartsWith("using System.Windows.", StringComparison.Ordinal) ||
                        trimmed.StartsWith("using Sandbox.Session", StringComparison.Ordinal) ||
                        trimmed.StartsWith("using Miliastra.Bridge", StringComparison.Ordinal))
                        throw new Exception($"Forbidden host/UI namespace in {source}");
                }
            }
        }
        string validationRow = Path.Combine(root, "dotnet", "Sandbox.Workspace", "ValidationRow.cs");
        string canvasProject = Path.Combine(root, "dotnet", "Sandbox.Canvas", "WpfCanvas.csproj");
        if (!File.Exists(validationRow) || !XDocument.Load(canvasProject).Descendants("Compile")
            .Any(x => ((string?)x.Attribute("Include"))?.Replace('\\', '/') == "../Sandbox.Workspace/ValidationRow.cs"))
            throw new Exception("Canvas must link the Workspace validation DTO");
        Console.WriteLine("Module dependency boundaries passed");
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "libs", "Miliastra.Data", "Miliastra.Data.csproj")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Cannot locate repository root");
    }
}
