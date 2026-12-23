// 実nupkg内の3 DLLから、デバッグに必要なPortable PDBを直接検査する。
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

if (args.Length != 2 && !(args.Length == 3 && args[2] == "--monorepo"))
    throw new ArgumentException("Usage: check_debug_symbols.cs <package> <commit> [--monorepo]");

// The two-argument command verifies the published baseline under its original provenance.
string repository = args.Length == 3 ? "Immutive" : "ValueCollections";
string prefix = $"https://raw.githubusercontent.com/Immutive/{repository}/{args[1]}/";
string[] assemblies =
[
    "lib/netstandard2.0/Immutive.ValueCollections.dll",
    "lib/net10.0/Immutive.ValueCollections.dll",
    "analyzers/dotnet/cs/Immutive.ValueCollections.Analyzers.dll"
];
Guid sourceLinkKind = new("CC110556-A091-4D38-9FEC-25AB9A351A6A");
using var archive = ZipFile.OpenRead(args[0]);

foreach (string path in assemblies)
{
    var asset = archive.GetEntry(path) ?? throw new InvalidDataException($"Missing DLL: {path}");
    using var stream = new MemoryStream();
    using (var input = asset.Open())
        input.CopyTo(stream);
    stream.Position = 0;
    using var pe = new PEReader(stream);
    var embedded = pe.ReadDebugDirectory().Where(e => e.Type == DebugDirectoryEntryType.EmbeddedPortablePdb).ToArray();
    Require(embedded.Length == 1, $"{path}: expected one embedded Portable PDB.");

    using var provider = pe.ReadEmbeddedPortablePdbDebugDirectoryData(embedded[0]);
    var pdb = provider.GetMetadataReader();
    Require(pdb.Documents.Count > 0, $"{path}: no source documents.");
    bool hasSequencePoint = false;
    foreach (var method in pdb.MethodDebugInformation)
    {
        foreach (var point in pdb.GetMethodDebugInformation(method).GetSequencePoints())
        {
            if (!point.IsHidden)
            {
                hasSequencePoint = true;
                break;
            }
        }
        if (hasSequencePoint)
            break;
    }
    Require(hasSequencePoint, $"{path}: no visible sequence points.");

    var sourceLinks = pdb.CustomDebugInformation
        .Select(pdb.GetCustomDebugInformation)
        .Where(info => pdb.GetGuid(info.Kind) == sourceLinkKind)
        .ToArray();
    Require(sourceLinks.Length == 1, $"{path}: expected one Source Link record.");
    using var json = JsonDocument.Parse(pdb.GetBlobBytes(sourceLinks[0].Value));
    var documents = json.RootElement.GetProperty("documents").EnumerateObject().ToArray();
    Require(documents.Length > 0 && documents.All(document =>
        document.Value.ValueKind == JsonValueKind.String &&
        document.Value.GetString()!.StartsWith(prefix, StringComparison.Ordinal)),
        $"{path}: Source Link does not point to the verified commit.");
    Console.WriteLine($"{path}: embedded Portable PDB, sequence points and Source Link verified ({asset.Length} bytes).");
}

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidDataException(message);
}
