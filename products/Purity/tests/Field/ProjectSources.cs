using System.Xml.Linq;

// Read the literal Compile items used by the four checkout projects.
// No imported targets or tasks are executed by the census.
internal static class ProjectSources
{
    internal static IEnumerable<string> Read(string folder)
    {
        var project = XDocument.Load(Directory.GetFiles(folder, "*.csproj").Single());
        var defaults = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar)
                .Any(s => s is "bin" or "obj"));
        return Select(folder, defaults, project);
    }

    private static IEnumerable<string> Select(string folder, IEnumerable<string> defaults, XDocument project)
    {
        var files = defaults.ToHashSet(StringComparer.Ordinal);
        foreach (var item in project.Descendants("Compile"))
        {
            var include = (string?)item.Attribute("Include");
            var remove = (string?)item.Attribute("Remove");
            var path = include ?? remove;
            if (string.IsNullOrWhiteSpace(path) || include != null && remove != null ||
                item.AncestorsAndSelf().Any(node => node.Attribute("Condition") != null) ||
                item.Attribute("Exclude") != null || path.IndexOfAny(['*', '?', ';', '$', '@', '%']) >= 0)
                throw new InvalidOperationException($"Review census inputs in {folder}: {item}");

            var file = Path.GetFullPath(path.Replace('\\', '/'), folder);
            if (include != null) files.Add(file);
            else files.Remove(file);
        }
        return files.Order(StringComparer.Ordinal);
    }

    internal static void Check()
    {
        var root = Path.GetFullPath("Library");
        var keep = Path.Combine(root, "Model.cs");
        var tool = Path.Combine(root, "tools", "Standalone.cs");
        var shared = Path.GetFullPath("../Shared/Rules.cs", root);
        var items = XDocument.Parse("""
            <Project><ItemGroup>
              <Compile Include="../Shared/Rules.cs" Link="Rules.cs" />
              <Compile Remove="tools/Standalone.cs" />
              <Compile Remove="Model.cs" />
              <Compile Include="Model.cs" />
            </ItemGroup></Project>
            """);
        if (!Select(root, [keep, tool], items).SequenceEqual(new[] { keep, shared }.Order(StringComparer.Ordinal)))
            throw new InvalidOperationException("Expected the library and linked file without the standalone tool.");
    }
}
