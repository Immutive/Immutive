using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis.CSharp;

ExternalBody.Check();
ExternalBody.CheckSdk();

// Report direct metadata references in the SDK's type initializer without running it.
using var image = File.OpenRead(typeof(SyntaxFacts).Assembly.Location);
using var reader = new PEReader(image);
var md = reader.GetMetadataReader();
var owner = md.TypeDefinitions.Select(md.GetTypeDefinition)
    .Single(t => md.StringComparer.Equals(t.Namespace, "Microsoft.CodeAnalysis.CSharp") &&
                 md.StringComparer.Equals(t.Name, "SyntaxFacts"));
Console.WriteLine("Initializer check " + LeafBody.SafeInitializer(reader, md, owner));
var ctor = owner.GetMethods().Select(md.GetMethodDefinition)
    .Single(m => md.StringComparer.Equals(m.Name, ".cctor"));

Console.WriteLine($"SDK CSharp {md.GetAssemblyDefinition().Version}, {md.GetGuid(md.GetModuleDefinition().Mvid)}");

var codes = typeof(OpCodes).GetFields().Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => (int)(ushort)c.Value);
var visited = new HashSet<int>();
Inspect(ctor);

void Inspect(MethodDefinition method)
{
    if (!visited.Add(method.RelativeVirtualAddress)) return;
    var il = reader.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
    Console.WriteLine($"{Name(method.GetDeclaringType())}.{md.GetString(method.Name)} length={il.Length}");
    while (il.RemainingBytes > 0)
    {
        int offset = il.Offset;
        int first = il.ReadByte();
        var op = codes[first == 0xfe ? 0xfe00 | il.ReadByte() : first];
        switch (op.OperandType)
        {
            case OperandType.InlineField:
            case OperandType.InlineMethod:
            case OperandType.InlineType:
                var target = MetadataTokens.EntityHandle(il.ReadInt32());
                Console.WriteLine($"{offset:X4} {op.Name} {Name(target)}");
                if (op == OpCodes.Newobj && target.Kind == HandleKind.MethodDefinition)
                {
                    var helper = md.GetMethodDefinition((MethodDefinitionHandle)target);
                    var type = md.GetTypeDefinition(helper.GetDeclaringType());
                    foreach (var init in type.GetMethods().Select(md.GetMethodDefinition).Where(m => md.StringComparer.Equals(m.Name, ".cctor")))
                        Inspect(init);
                    Inspect(helper);
                }
                break;
            case OperandType.InlineNone: Console.WriteLine($"{offset:X4} {op.Name}"); break;
            case OperandType.ShortInlineBrTarget:
            case OperandType.ShortInlineI:
            case OperandType.ShortInlineVar: il.Offset++; break;
            case OperandType.InlineVar: il.Offset += 2; break;
            case OperandType.InlineI8:
            case OperandType.InlineR: il.Offset += 8; break;
            case OperandType.InlineSwitch: int count = il.ReadInt32(); il.Offset += count * 4; break;
            default: il.Offset += 4; break;
        }
    }
}

string Name(EntityHandle handle) => handle.Kind switch
{
    HandleKind.TypeDefinition => md.GetString(md.GetTypeDefinition((TypeDefinitionHandle)handle).Name),
    HandleKind.MethodDefinition => Name(md.GetMethodDefinition((MethodDefinitionHandle)handle).GetDeclaringType()) + "." + md.GetString(md.GetMethodDefinition((MethodDefinitionHandle)handle).Name),
    HandleKind.FieldDefinition => md.GetString(md.GetFieldDefinition((FieldDefinitionHandle)handle).Name),
    HandleKind.MethodSpecification => Name(md.GetMethodSpecification((MethodSpecificationHandle)handle).Method),
    HandleKind.MemberReference => Name(md.GetMemberReference((MemberReferenceHandle)handle).Parent) + "." +
                                  md.GetString(md.GetMemberReference((MemberReferenceHandle)handle).Name),
    HandleKind.TypeReference => md.GetString(md.GetTypeReference((TypeReferenceHandle)handle).Name),
    _ => handle.Kind.ToString()
};

foreach(var field in owner.GetFields().Select(md.GetFieldDefinition)) Console.WriteLine("Field " + md.GetString(field.Name) + " " + field.Attributes + " " + Convert.ToHexString(md.GetBlobBytes(field.Signature)));
var helperType = md.TypeDefinitions.Select(md.GetTypeDefinition).Single(t => md.StringComparer.Equals(t.Name, "SyntaxKindEqualityComparer"));
Console.WriteLine("Helper " + helperType.Attributes + " base=" + Name(helperType.BaseType) + " fields=" + helperType.GetFields().Count + " owner=" + (helperType.IsNested ? Name(helperType.GetDeclaringType()) : "-"));
foreach (var member in helperType.GetMethods().Select(md.GetMethodDefinition)) Console.WriteLine("Member " + md.GetString(member.Name) + " " + member.Attributes + " " + member.ImplAttributes + " " + Convert.ToHexString(md.GetBlobBytes(member.Signature)));
