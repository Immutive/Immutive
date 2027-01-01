using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

// A transcription check for one pinned SDK. Never loads the subject.
if (args.Length != 1) throw new ArgumentException("Expected path to dotnet-format/Microsoft.CodeAnalysis.dll");
byte[] image = File.ReadAllBytes(args.Single());
if (Convert.ToHexStringLower(SHA256.HashData(image)) != "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70")
    throw new InvalidDataException("Reinspect the implementation before using a different SDK");
using var pe = new PEReader(new MemoryStream(image));
var md = pe.GetMetadataReader();
foreach (var (rid, sig) in new[] { (0x139, "0002090909"), (0x13a, "0002080808") })
{
    var m = md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(rid));
    var type = md.GetTypeDefinition(m.GetDeclaringType());
    var il = pe.GetMethodBody(m.RelativeVirtualAddress);
    if (md.GetString(type.Namespace) != "Roslyn.Utilities" || md.GetString(type.Name) != "BitArithmeticUtilities" ||
        md.GetString(m.Name) != "Align" || Convert.ToHexString(md.GetBlobBytes(m.Signature)) != sig ||
        !il.ExceptionRegions.IsEmpty || Convert.ToHexString(il.GetILBytes()!) != "02031759665F0A06023302062A0603582A")
        throw new InvalidDataException("signature or body changed");
    Console.WriteLine($"Align 0x06{rid:X6} {sig} {Convert.ToHexString(il.GetILBytes()!)}");
}
var caller = md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(0x55c));
if (md.GetString(caller.Name) != "PopulateFieldRvaTableRows" ||
    !pe.GetMethodBody(caller.RelativeVirtualAddress).GetILBytes()!.AsSpan(0x34, 7)
        .SequenceEqual(Convert.FromHexString("031E283A010006")))
    throw new InvalidDataException("expected direct call with 8");
Console.WriteLine("PopulateFieldRvaTableRows IL_0034 ldarg.1, ldc.i4.8, call 0x0600013A");
