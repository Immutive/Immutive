using System.Xml.Linq;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Immutive.Purity;

if (args is ["--runtime", var directory, var output])
{
    RuntimeEvidence.Write(directory, output);
    return;
}

// Inventory the declared public surface of a targeting pack, never the host runtime.
if (args.Length != 2) throw new ArgumentException("Expected a Microsoft.NETCore.App.Ref version folder and output TSV");
var pack = new DirectoryInfo(args[0]);
var pending = FrameworkCatalog.Signatures().ToHashSet(StringComparer.Ordinal);
var manifest = XElement.Load(Path.Combine(pack.FullName, "data", "FrameworkList.xml"));
if ((string?)manifest.Attribute("FrameworkName") != "Microsoft.NETCore.App") throw new InvalidDataException("Wrong pack");
var tfm = "net" + manifest.Attribute("TargetFrameworkVersion")!.Value;
var files = manifest.Elements("File").Where(f => (string?)f.Attribute("Type") == "Managed")
    .Select(f => f.Attribute("Path")!.Value).Order(StringComparer.Ordinal).ToArray();
var actual = Directory.GetFiles(Path.Combine(pack.FullName, "ref", tfm), "*.dll")
    .Select(f => Path.GetRelativePath(pack.FullName, f).Replace('\\','/')).Order(StringComparer.Ordinal);
if (files.Length == 0 || !files.SequenceEqual(actual)) throw new InvalidDataException("Incomplete or modified pack");
var references = files.Select(f => MetadataReference.CreateFromFile(Path.Combine(pack.FullName, f))).ToArray();
var compilation = CSharpCompilation.Create("Inventory", references: references,
    options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var rows = new SortedDictionary<string, string>(StringComparer.Ordinal);
var assemblies = new HashSet<string>(StringComparer.Ordinal);
foreach (var reference in references)
{
    if (compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly ||
        !assemblies.Add(assembly.Name)) throw new InvalidDataException(reference.Display);
    Walk(assembly.GlobalNamespace, assembly.Name);
}

void Walk(INamespaceOrTypeSymbol container, string assembly)
{
    foreach (var symbol in container.GetMembers())
    {
        if (symbol is INamespaceSymbol ns) { Walk(ns, assembly); continue; }
        if (symbol.DeclaredAccessibility != Accessibility.Public || symbol.IsImplicitlyDeclared) continue;
        if (symbol is INamedTypeSymbol type) { Walk(type, assembly); continue; }
        // One row per property/event, not for each accessor. Include constructors and operators.
        if (symbol is IMethodSymbol { AssociatedSymbol: not null } || symbol is IFieldSymbol { AssociatedSymbol: not null }) continue;
        string id = symbol.GetDocumentationCommentId() ?? throw new InvalidDataException(symbol.ToString());
        var rule = FrameworkCatalog.Lookup(compilation, symbol);
        if (rule != FrameworkRule.Unknown && !pending.Remove(id) && symbol is IMethodSymbol)
            pending.Remove(symbol.ContainingType.ToDisplayString() + "." + symbol.Name);
        var key = assembly + "\t" + id;
        if (!rows.TryAdd(key, string.Join("\t", assembly, symbol.ContainingNamespace.ToDisplayString(),
            id, symbol.Kind, FrameworkCatalog.Category(rule), rule, Declaration.Describe(symbol, rule),
            Declaration.Scope(symbol, rule))))
            throw new InvalidDataException("Duplicate API " + key);
    }
}

var contents = "Assembly\tNamespace\tId\tKind\tCategory\tRule\tBasis\tRead\tWrite\tDeterminism\tException\tCondition\tShape\tScope\n" + string.Join("\n", rows.Values) + "\n";
File.WriteAllText(args[1], contents);
File.WriteAllLines(args[1] + ".unmatched", pending.Order(StringComparer.Ordinal));
Console.WriteLine($"{pack.Name} {tfm} {assemblies.Count} assemblies {rows.Count} public members");
foreach (var group in rows.Values.GroupBy(x => x.Split('\t')[4]).OrderBy(g => g.Key, StringComparer.Ordinal))
    Console.WriteLine($"{group.Key} {group.Count()}");
Console.WriteLine(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(args[1]))));
