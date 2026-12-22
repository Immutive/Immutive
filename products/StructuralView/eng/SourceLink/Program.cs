using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

// Read the actual DLLs as data. Never load or execute the library or analyzer.
var modules = new List<object>();
foreach (var package in args[..^1])
{
    using var archive = ZipFile.OpenRead(package);
    foreach (var entry in archive.Entries.Where(e => e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
        modules.Add(Inspect(entry));
}
File.WriteAllText(args[^1], JsonSerializer.Serialize(modules));

static object Inspect(ZipArchiveEntry entry)
{
    using var buffer = new MemoryStream();
    using (var input = entry.Open()) input.CopyTo(buffer);
    buffer.Position = 0;
    using var pe = new PEReader(buffer);
    var directory = pe.ReadDebugDirectory();
    var codeView = directory.Single(d => d.Type == DebugDirectoryEntryType.CodeView);
    var header = pe.ReadCodeViewDebugDirectoryData(codeView);
    var embedded = directory.Where(d => d.Type == DebugDirectoryEntryType.EmbeddedPortablePdb).ToArray();
    if (embedded.Length != 1 || header.Path != Path.ChangeExtension(entry.Name, ".pdb"))
        throw new InvalidDataException($"{entry.Name}: expected one embedded PDB and a file name in CodeView.");

    using var provider = pe.ReadEmbeddedPortablePdbDebugDirectoryData(embedded[0]);
    var reader = provider.GetMetadataReader();
    var id = new BlobContentId(reader.DebugMetadataHeader!.Id);
    if (header.Guid != id.Guid || codeView.Stamp != id.Stamp)
        throw new InvalidDataException($"{entry.Name}: CodeView and PDB identifiers differ.");

    var sourceLink = new Guid("CC110556-A091-4D38-9FEC-25AB9A351A6A");
    var embeddedSource = new Guid("0E8A571B-6926-466E-B4AD-8AB04611F5FE");
    var sha256 = new Guid("8829D00F-11B8-4213-878B-770E8597AC16");
    var link = reader.CustomDebugInformation.Select(reader.GetCustomDebugInformation)
        .Single(c => reader.GetGuid(c.Kind) == sourceLink && c.Parent.Kind == HandleKind.ModuleDefinition);
    using var json = JsonDocument.Parse(reader.GetBlobBytes(link.Value));
    var documents = new List<object>();
    foreach (var handle in reader.Documents)
    {
        var doc = reader.GetDocument(handle);
        var path = reader.GetString(doc.Name);
        var hash = reader.GetBlobBytes(doc.Hash);
        if (reader.GetGuid(doc.HashAlgorithm) != sha256 || hash.Length != SHA256.HashSizeInBytes)
            throw new InvalidDataException($"{path}: expected a SHA-256 checksum.");
        var sources = reader.GetCustomDebugInformation(handle).Select(reader.GetCustomDebugInformation)
            .Where(c => reader.GetGuid(c.Kind) == embeddedSource).ToArray();
        if (sources.Length != 0)
        {
            var bytes = reader.GetBlobBytes(sources.Single().Value);
            if (!EmbeddedHash(bytes).SequenceEqual(hash))
                throw new InvalidDataException($"{path}: embedded source checksum mismatch.");
        }
        documents.Add(new { path, hash = Convert.ToHexStringLower(hash), embedded = sources.Length != 0 });
    }
    return new { name = entry.FullName, map = json.RootElement.Clone(), documents };
}

static byte[] EmbeddedHash(byte[] bytes)
{
    // Portable PDB Embedded Source stores the uncompressed length or zero for plain text.
    int size = BinaryPrimitives.ReadInt32LittleEndian(bytes);
    if (size == 0) return SHA256.HashData(bytes.AsSpan(4));
    using var input = new MemoryStream(bytes, 4, bytes.Length - 4);
    using var inflate = new DeflateStream(input, CompressionMode.Decompress);
    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    Span<byte> block = stackalloc byte[8192];
    int length;
    while ((length = inflate.Read(block)) > 0)
    {
        if (length > size) throw new InvalidDataException("Invalid embedded source length.");
        hash.AppendData(block[..length]);
        size -= length;
    }
    if (size != 0) throw new InvalidDataException("Truncated embedded source.");
    return hash.GetHashAndReset();
}
