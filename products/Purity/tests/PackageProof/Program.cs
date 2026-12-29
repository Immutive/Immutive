using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

// Inspect the packaged PE files as data. No load from a local build or a
// running compiler can substitute its own assembly or resolver here.
if (args is not [var package, var commit] || commit.Length is not (40 or 64) ||
    !commit.All(char.IsAsciiHexDigit))
    throw new ArgumentException("Usage: PackageProof <nupkg> <full git commit> (run in products/Purity)");

const string product = "Immutive.Purity";
const string codeFixes = product + ".CodeFixes";
const string analyzers = product + ".Analyzers";
const string folder = "analyzers/dotnet/cs/";
string prefix = $"https://raw.githubusercontent.com/Immutive/Immutive/{commit}/";
using var archive = ZipFile.OpenRead(package);
var dlls = archive.Entries.Where(e => e.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToArray();
Require(dlls.Length == 2, "Expected only the analyzer and code fix DLLs");
using (var stream = archive.Entries.Single(e => e.FullName == product + ".nuspec").Open())
{
    var spec = XDocument.Load(stream);
    var version = XDocument.Load("Directory.Build.props").Descendants("Version").Single().Value;
    string Field(string name) => spec.Descendants().Single(e => e.Name.LocalName == name).Value;
    Require(Field("id") == product && Field("version") == version, "Unexpected package identity");
    var repository = spec.Descendants().Single(e => e.Name.LocalName == "repository");
    Require((string?)repository.Attribute("type") == "git" &&
        (string?)repository.Attribute("url") == "https://github.com/Immutive/Immutive" &&
        (string?)repository.Attribute("commit") == commit, "Package repository or commit mismatch");
}
Verify(analyzers, product);
Verify(codeFixes, codeFixes);

void Verify(string name, string project)
{
    var asset = dlls.Single(e => e.FullName == folder + name + ".dll");
    using var contents = new MemoryStream();
    using (var stream = asset.Open()) stream.CopyTo(contents);
    contents.Position = 0;
    using var pe = new PEReader(contents);
    var metadata = pe.GetMetadataReader();
    Require(metadata.GetString(metadata.GetAssemblyDefinition().Name) == name, $"Wrong assembly in {asset.FullName}");
    var references = metadata.AssemblyReferences.Select(h => metadata.GetString(metadata.GetAssemblyReference(h).Name))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);
    var publicTypes = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition)
        .Where(type => (type.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.Public &&
            metadata.GetString(type.Namespace) == product)
        .Select(type => metadata.GetString(type.Name)).ToHashSet();
    if (name == analyzers)
    {
        Require(publicTypes.Contains("PurityAnalyzer") && publicTypes.Contains("MarkerGenerator") &&
            references.Contains("Microsoft.CodeAnalysis"), "Missing compiler analyzer or generator");
        Require(!references.Any(r => r.Contains("Workspaces", StringComparison.OrdinalIgnoreCase) ||
            r.Contains("Features", StringComparison.OrdinalIgnoreCase) ||
            r.StartsWith("System.Composition", StringComparison.OrdinalIgnoreCase) ||
            r.Equals(codeFixes, StringComparison.OrdinalIgnoreCase)), "The compiler analyzer references IDE components");
    }
    else
    {
        Require(publicTypes.Contains("WidenBeforeArithmeticFix") && references.Contains("Microsoft.CodeAnalysis.Workspaces"),
            "Missing public code fix provider or its workspace reference");
    }

    var embedded = pe.ReadDebugDirectory().Single(e => e.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);
    using var provider = pe.ReadEmbeddedPortablePdbDebugDirectoryData(embedded);
    var pdb = provider.GetMetadataReader();
    Require(pdb.MethodDebugInformation.Select(pdb.GetMethodDebugInformation)
        .Any(method => method.GetSequencePoints().Any(point => !point.IsHidden)), $"{name} lacks visible sequence points");
    var sourceLink = new Guid("CC110556-A091-4D38-9FEC-25AB9A351A6A");
    var record = pdb.CustomDebugInformation.Select(pdb.GetCustomDebugInformation)
        .Single(d => d.Parent.Kind == HandleKind.ModuleDefinition && pdb.GetGuid(d.Kind) == sourceLink);
    using var json = JsonDocument.Parse(pdb.GetBlobBytes(record.Value));
    var links = json.RootElement.GetProperty("documents").EnumerateObject()
        .Select(p => (Root: Slashes(p.Name), Url: p.Value.GetString()!)).ToArray();
    Require(links.Length > 0 && links.All(l => l.Root.EndsWith("/*", StringComparison.Ordinal) &&
        l.Url.StartsWith(prefix, StringComparison.Ordinal) && l.Url.EndsWith("/*", StringComparison.Ordinal)),
        $"{name} lacks Source Link mappings to {commit}");

    // Use checkout paths for all disk reads. A path from PDB metadata is
    // matched only against this inventory, including nested source files.
    string directory = Path.Combine("src", project);
    string relative = $"products/Purity/src/{project}/";
    var files = Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
        .Where(f => !Slashes(Path.GetRelativePath(directory, f)).Split('/').Any(p => p is "obj" or "bin"))
        .ToDictionary(f => prefix + relative + Slashes(Path.GetRelativePath(directory, f)), StringComparer.Ordinal);
    int total = files.Count, eol = 0;
    var sha256 = new Guid("8829D00F-11B8-4213-878B-770E8597AC16");
    foreach (var handle in pdb.Documents)
    {
        var document = pdb.GetDocument(handle);
        string path = Slashes(pdb.GetString(document.Name));
        if (!path.EndsWith(".cs", StringComparison.Ordinal)) continue;
        var mapping = links.Single(l => path.StartsWith(l.Root[..^1], StringComparison.Ordinal));
        string url = mapping.Url[..^1] + path[(mapping.Root.Length - 1)..];
        if (url.StartsWith(prefix + relative + "obj/", StringComparison.Ordinal)) continue;
        if (!files.Remove(url, out var file)) throw new InvalidDataException($"Unexpected source mapping: {url}");
        Require(pdb.GetGuid(document.HashAlgorithm) == sha256, $"Missing SHA-256 for {file}");
        var expected = pdb.GetBlobBytes(document.Hash);
        var bytes = File.ReadAllBytes(file);
        if (SHA256.HashData(bytes).SequenceEqual(expected)) continue;

        // A cross-OS checkout can consistently translate LF to CRLF. Preserve
        // every other byte, including the BOM, whitespace and final newline.
        var utf8 = new UTF8Encoding(false, true);
        string text = utf8.GetString(bytes);
        string rest = text.Replace("\r\n", "");
        Require(!rest.Contains('\r') && (!text.Contains('\r') || !rest.Contains('\n')),
            $"Checksum mismatch with mixed line endings: {file}");
        string other = text.Contains('\r') ? text.Replace("\r\n", "\n") : text.Replace("\n", "\r\n");
        Require(SHA256.HashData(utf8.GetBytes(other)).SequenceEqual(expected), $"Checksum mismatch: {file}");
        ++eol;
    }
    Require(total > 0 && files.Count == 0, $"{name} missing source documents: {string.Join(", ", files.Values)}");
    Console.WriteLine($"PASS {name} embedded symbols, Source Link and {total} source checksums ({eol} EOL conversions) at {commit}");
}

static string Slashes(string path) => path.Replace('\\', '/');
static void Require(bool condition, string reason)
{
    if (!condition) throw new InvalidDataException(reason);
}
