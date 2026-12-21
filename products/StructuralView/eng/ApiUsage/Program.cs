using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using System.Xml.Linq;

if (args is not ([] or ["--existing"]) || !File.Exists("StructuralView.slnx"))
    throw new ArgumentException("From the repository root: dotnet run -c Release --project eng/ApiUsage [-- --existing]");

const string output = "artifacts/api-usage";
Directory.CreateDirectory(output);
var clients = new[] { "examples", "samples", "site", "tests" }.Where(Directory.Exists)
    .SelectMany(folder => Directory.EnumerateFiles(folder, "*.csproj", SearchOption.AllDirectories))
    .Select(file => file.Replace('\\', '/'))
    .Where(file => !file.Split('/').Any(part => part is "obj" or "bin" or "node_modules"))
    .Order(StringComparer.Ordinal).ToArray();
if (clients.Length == 0) throw new InvalidDataException("No consumer projects found.");

if (args.Length == 0)
{
    // Build only the consumers and their dependencies, including projects outside the normal solution.
    // 通常のソリューション外にあるサイトも含め、利用側とその依存先だけをビルドする。
    const string solution = output + "/Consumers.slnx";
    var projects = clients.Concat(Directory.EnumerateFiles("src", "*.csproj", SearchOption.AllDirectories)
        .Where(p => !p.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")));
    new XElement("Solution", projects.Select(p =>
        new XElement("Project", new XAttribute("Path", Path.GetRelativePath(output, p).Replace('\\', '/'))))).Save(solution);
    using var build = Process.Start("dotnet", $"build {solution} -c Release -m:2 -warnaserror")!;
    build.WaitForExit();
    if (build.ExitCode != 0) return build.ExitCode;
}

const string library = Signatures.Library + ".dll";
var bytes = File.ReadAllBytes($"src/StructuralView/bin/Release/net10.0/{library}");
using var runtime = new PEReader(new MemoryStream(bytes));
var names = new Signatures();
var catalog = names.Catalog(runtime.GetMetadataReader());
var uses = new HashSet<Use>();
var assemblies = new List<string> { "scope\tproject\ttarget\tfile" };
foreach (string project in clients)
{
    var xml = XElement.Load(project);
    string? Property(string key) => xml.Descendants(key).SingleOrDefault()?.Value;
    var targets = Property("TargetFrameworks") ?? Property("TargetFramework")
        ?? throw new InvalidDataException($"No target frameworks in {project}.");
    string assembly = Property("AssemblyName") ?? Path.GetFileNameWithoutExtension(project);
    string scope = project.StartsWith("tests/", StringComparison.Ordinal) || assembly.EndsWith(".Tests", StringComparison.Ordinal)
        ? "tests" : project.StartsWith("site/", StringComparison.Ordinal) ? "site" : "examples";
    foreach (var target in targets.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        string folder = $"{Path.GetDirectoryName(project)!.Replace('\\', '/')}/bin/Release/{target}";
        string path = $"{folder}/{assembly}.dll";
        string copy = $"{folder}/{library}";
        if (File.Exists(copy) && !bytes.AsSpan().SequenceEqual(File.ReadAllBytes(copy)))
            throw new InvalidDataException($"Different runtime dependency at {copy}. Rebuild the consumers.");
        uses.UnionWith(Calls.Scan(path, scope, project, target, names, catalog));
        assemblies.Add($"{scope}\t{project}\t{target}\t{path}");
    }
}

// Match complete signatures first. Shorten names only in the reports.
// 完全な署名を照合した後、表示するときだけ共通の名前空間を省略する。
var prefixes = new Regex(@"\[System\.[\w.]+\]|\[Immutive\.StructuralView\]Immutive\.StructuralView\.");
var members = catalog.Where(m => m.Value != null).ToDictionary(m => m.Key, m => prefixes.Replace(m.Key, ""));
if (members.Count != members.Values.Distinct().Count()) throw new InvalidDataException("Ambiguous display signature.");
var references = uses.ToLookup(u => u.Member);
var records = new List<string> { "status\tkind\tmember\texample\tsite\ttest\tother_evidence" };
foreach (var (member, signature) in members.OrderBy(m => m.Value, StringComparer.Ordinal))
{
    var evidence = references[member];
    string? First(string scope) => evidence.Where(u => u.Scope == scope && u.Evidence == "direct")
        .Select(u => u.Source).Order(StringComparer.Ordinal).FirstOrDefault();
    var example = First("examples");
    var site = First("site");
    var test = First("tests");
    var other = string.Join(',', evidence.Select(u => u.Evidence).Where(e => e != "direct").Distinct().Order(StringComparer.Ordinal));
    var status = example != null || site != null ? "sample" : test != null ? "test-only" : other != "" ? "other-only" : "none";
    records.Add($"{status}\t{catalog[member]}\t{signature}\t{example}\t{site}\t{test}\t{other}");
}
File.WriteAllLines(output + "/assemblies.tsv", assemblies);
File.WriteAllLines(output + "/members.tsv", records);
File.WriteAllLines(output + "/references.tsv", uses.Select(u =>
        $"{members[u.Member]}\t{u.Scope}\t{u.Evidence}\t{u.Project}\t{u.Target}\t{u.Source}")
    .Order(StringComparer.Ordinal).Prepend("member\tscope\tevidence\tproject\ttarget\tsource"));

Console.WriteLine($"Static references only. {clients.Length} projects, {assemblies.Count - 1} assemblies, " +
    $"{members.Count} public methods including separate accessors. Reports in {output}/");
foreach (var group in records.Skip(1).GroupBy(line => line.Split('\t')[0]).OrderBy(g => g.Key, StringComparer.Ordinal))
    Console.WriteLine($"{group.Key}\t{group.Count()}");
return 0;
