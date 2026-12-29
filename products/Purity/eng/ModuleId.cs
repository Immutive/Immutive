#:property PublishAot=false
// Read the MVID without loading or executing the referenced assembly.
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

if (args.Length != 1) throw new ArgumentException("Expected the path of one implementation DLL.");
using var stream = File.OpenRead(args[0]);
using var pe = new PEReader(stream);
var metadata = pe.GetMetadataReader();
Console.WriteLine(metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString("D"));
