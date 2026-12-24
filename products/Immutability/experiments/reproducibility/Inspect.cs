#:property PublishAot=false
// Read managed code as data. IL operands can refer to strings via metadata tokens,
// so compare the user strings separately, before and after newline normalization.
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

using var archive = ZipFile.OpenRead(args[0]);
using var input = archive.Entries.Single(e => e.FullName.EndsWith(".dll", StringComparison.Ordinal)).Open();
using var buffer = new MemoryStream();
input.CopyTo(buffer);
buffer.Position = 0;
using var pe = new PEReader(buffer);
var reader = pe.GetMetadataReader();
var bodies = reader.MethodDefinitions.Select(reader.GetMethodDefinition)
    .Where(m => m.RelativeVirtualAddress != 0)
    .Select(m => pe.GetMethodBody(m.RelativeVirtualAddress).GetILBytes()).ToArray();
var strings = new List<string>();
for (var value = reader.GetNextHandle(default(UserStringHandle)); !value.IsNil; value = reader.GetNextHandle(value))
    strings.Add(reader.GetUserString(value));
if (bodies.Length == 0 || !strings.Any(s => s.Contains("class ImmutableAttribute")))
    throw new InvalidDataException("Missing analyzer methods or attribute source");
var debug = pe.ReadDebugDirectory();
var pdb = debug.Single(d => d.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);
File.WriteAllBytes(args[1], JsonSerializer.SerializeToUtf8Bytes(new
{
    deterministic = debug.Any(d => d.Type == DebugDirectoryEntryType.Reproducible),
    methods = bodies.Length,
    il = Hash(bodies),
    userStrings = Hash(strings),
    userStringsLf = Hash(strings.Select(s => s.Replace("\r\n", "\n"))),
    embeddedPdb = Convert.ToHexStringLower(SHA256.HashData(buffer.GetBuffer().AsSpan(pdb.DataPointer, pdb.DataSize)))
}));

static string Hash(object data) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));
