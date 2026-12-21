using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

internal sealed record Use(string Member, string Scope, string Project, string Target, string Source, string Evidence);

internal static class Calls
{
    private static readonly Dictionary<ushort, OpCode> Codes = typeof(OpCodes).GetFields()
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(code => unchecked((ushort)code.Value));

    public static IEnumerable<Use> Scan(string path, string scope, string project, string target,
        Signatures names, Dictionary<string, string?> catalog)
    {
        using var pe = new PEReader(File.OpenRead(path));
        var reader = pe.GetMetadataReader();
        if (!pe.TryOpenAssociatedPortablePdb(path, File.OpenRead, out var provider, out _) || provider == null)
            throw new InvalidDataException($"No matching portable PDB for {path}.");
        using var symbols = provider;
        var pdb = symbols.GetMetadataReader();

        var members = new Dictionary<EntityHandle, string>();
        foreach (var handle in reader.MemberReferences)
        {
            var member = names.Reference(reader, reader.GetMemberReference(handle));
            if (member == null) continue;
            if (!catalog.TryGetValue(member, out var kind))
                throw new InvalidDataException($"Cannot match {member} from {path}.");
            if (kind != null) members.Add(handle, member);
        }

        // A custom attribute has a constructor reference, but no corresponding newobj in the caller.
        // 属性のコンストラクタはメタデータ上の参照であり、利用側の newobj ではない。
        foreach (var handle in reader.CustomAttributes)
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (members.TryGetValue(attribute.Constructor, out var member))
                yield return new(member, scope, project, target, "", "attribute");
        }

        foreach (var handle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0) continue;
            var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
            var sequence = pdb.GetMethodDebugInformation(handle).GetSequencePoints().GetEnumerator();
            bool next = sequence.MoveNext();
            string source = "";
            while (il.RemainingBytes > 0)
            {
                int offset = il.Offset;
                byte first = il.ReadByte();
                var code = Codes[first == 0xfe ? (ushort)(0xfe00 | il.ReadByte()) : first];
                if (code.OperandType is not (OperandType.InlineMethod or OperandType.InlineTok))
                {
                    int size = code.OperandType switch
                    {
                        OperandType.InlineNone => 0,
                        OperandType.ShortInlineI or OperandType.ShortInlineVar or OperandType.ShortInlineBrTarget => 1,
                        OperandType.InlineVar => 2,
                        OperandType.InlineI8 or OperandType.InlineR => 8,
                        OperandType.InlineSwitch => checked(4 * il.ReadInt32()),
                        _ => 4
                    };
                    il.Offset += size;
                    continue;
                }
                var token = MetadataTokens.EntityHandle(il.ReadInt32());
                if (token.Kind == HandleKind.MethodSpecification)
                    token = reader.GetMethodSpecification((MethodSpecificationHandle)token).Method;
                if (!members.TryGetValue(token, out var member)) continue;

                while (next && sequence.Current.Offset <= offset)
                {
                    var point = sequence.Current;
                    source = point.IsHidden ? "" : Location(pdb, point);
                    next = sequence.MoveNext();
                }
                string evidence = code.Name switch
                {
                    "call" or "callvirt" or "newobj" or "jmp" when source == "" => "unmapped",
                    "call" or "callvirt" or "newobj" or "jmp" when source.Contains("/obj/", StringComparison.Ordinal)
                        || source.Contains(".g.cs:", StringComparison.Ordinal) => "generated",
                    "call" or "callvirt" or "newobj" or "jmp" => "direct",
                    "ldftn" or "ldvirtftn" => "pointer",
                    "ldtoken" => "token",
                    _ => throw new InvalidDataException($"Unexpected method operand {code.Name}.")
                };
                yield return new(member, scope, project, target, source, evidence);
            }
        }
    }

    private static string Location(MetadataReader pdb, SequencePoint point)
    {
        string file = pdb.GetString(pdb.GetDocument(point.Document).Name).Replace('\\', '/');
        if (file.StartsWith("/_/", StringComparison.Ordinal)) file = file[3..];
        else if (Path.IsPathRooted(file)) file = Path.GetRelativePath(".", file).Replace('\\', '/');
        return file + ":" + point.StartLine;
    }
}
