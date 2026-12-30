using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Offline observation of trusted, valid C# compiler output only. Never loaded
// into the analyzer. The optional declaration still reports a trust boundary.
internal static class LeafBody
{
    public static string Inspect(ImmutableArray<byte> image, string type, string method) =>
        Inspect(image, type, method, false, out _);

    public static string Review(ImmutableArray<byte> image, string type, string method, out string? declaration) =>
        Inspect(image, type, method, true, out declaration);

    private static string Inspect(ImmutableArray<byte> image, string type, string method, bool review, out string? declaration)
    {
        declaration = null;
        using var pe = new PEReader(image);
        if (pe.PEHeaders.CorHeader is not { Flags: var flags, ManagedNativeHeaderDirectory.Size: 0 } ||
            (flags & CorFlags.ILOnly) == 0 || !pe.HasMetadata) return "image";
        var reader = pe.GetMetadataReader();
        if (!reader.IsAssembly || reader.AssemblyFiles.Count != 0) return "image";
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var ctor = reader.GetCustomAttribute(handle).Constructor;
            var parent = ctor.Kind switch
            {
                HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType(),
                HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)ctor).Parent,
                _ => default(EntityHandle)
            };
            var name = parent.Kind switch
            {
                HandleKind.TypeReference => reader.GetTypeReference((TypeReferenceHandle)parent).Name,
                HandleKind.TypeDefinition => reader.GetTypeDefinition((TypeDefinitionHandle)parent).Name,
                _ => default
            };
            if (reader.StringComparer.Equals(name, "ReferenceAssemblyAttribute")) return "reference";
        }
        var types = reader.TypeDefinitions.Select(reader.GetTypeDefinition).Where(t =>
            !t.IsNested && (t.Namespace.IsNil ? "" : reader.GetString(t.Namespace) + ".") + reader.GetString(t.Name) == type)
            .Take(2).ToArray();
        const TypeAttributes required = TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed;
        if (types.Length != 1 || (types[0].Attributes & required) != required ||
            types[0].GetGenericParameters().Count != 0) return "type";
        var methods = types[0].GetMethods().Select(reader.GetMethodDefinition);
        var module = reader.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1));
        if (methods.Concat(module.GetMethods().Select(reader.GetMethodDefinition))
            .Any(m => reader.StringComparer.Equals(m.Name, ".cctor"))) return "initializer";
        var matches = methods.Where(m => reader.StringComparer.Equals(m.Name, method)).Take(2).ToArray();
        if (matches.Length != 1) return "method";
        var target = matches[0];
        if (target.Attributes != (MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig) ||
            target.ImplAttributes != MethodImplAttributes.IL || target.GetGenericParameters().Count != 0 ||
            target.RelativeVirtualAddress == 0) return "method";

        // Accept only default, by-value signatures without custom modifiers.
        var signature = reader.GetBlobReader(target.Signature);
        if (signature.ReadByte() != 0) return "signature";
        int count = signature.ReadCompressedInteger();
        if (count > 16 || signature.RemainingBytes != count + 1) return "signature";
        var result = Scalar(signature.ReadSignatureTypeCode());
        var parameters = new SignatureTypeCode[count];
        for (int i = 0; i < count; i++) parameters[i] = signature.ReadSignatureTypeCode();
        var args = Array.ConvertAll(parameters, Scalar);
        if (result == '?' || args.Contains('?')) return "signature";
        var body = pe.GetMethodBody(target.RelativeVirtualAddress);
        if (!body.LocalSignature.IsNil || !body.ExceptionRegions.IsEmpty ||
            body.MaxStack > 32 || body.Size > 4096) return "body";
        if (!Check(reader, body.GetILReader(), args, result, body.MaxStack)) return "operation";
        if (review)
        {
            // Use the same snapshot for the code, signature and pin. Restrict
            // spellings before writing C# and escape even reserved keywords.
            var parts = type.Split('.');
            if (!Identifier(method) || !parts.All(Identifier)) return "identifier";
            var id = reader.GetGuid(reader.GetModuleDefinition().Mvid);
            if (id == Guid.Empty) return "module";
            var owner = "global::@" + string.Join(".@", parts);
            var parameterList = string.Concat(parameters.Select(t => $", typeof({Keyword(t)})"));
            declaration = $"[assembly: global::Immutive.Purity.AssumePureAttribute(typeof({owner}), " +
                          $"\"{method}\"{parameterList}, ModuleVersionId = \"{id:D}\")]";
        }
        return "within-subset";
    }

    private static bool Identifier(string value) =>
        value.Length > 0 && !char.IsAsciiDigit(value[0]) && value.All(c => c == '_' || char.IsAsciiLetterOrDigit(c));

    // Stack categories alone lose the difference between bool, int and uint.
    private static string Keyword(SignatureTypeCode code) => code switch
    {
        SignatureTypeCode.Boolean => "bool",
        SignatureTypeCode.Int32 => "int",
        SignatureTypeCode.UInt32 => "uint",
        SignatureTypeCode.Int64 => "long",
        SignatureTypeCode.UInt64 => "ulong",
        SignatureTypeCode.String => "string",
        _ => throw new InvalidOperationException("Unsupported parameter type.")
    };

    private static char Scalar(SignatureTypeCode code) => code switch
    {
        SignatureTypeCode.Boolean or SignatureTypeCode.Int32 or SignatureTypeCode.UInt32 => 'i',
        SignatureTypeCode.Int64 or SignatureTypeCode.UInt64 => 'l',
        SignatureTypeCode.String => 's',
        _ => '?'
    };

    // One pass in byte order. Every byte must be covered, all jumps must
    // land on later instruction boundaries and incoming stack shapes must agree.
    private static bool Check(MetadataReader metadata, BlobReader il, char[] args, char result, int maxStack)
    {
        var incoming = new Dictionary<int, string>();
        string? stack = "";
        while (il.RemainingBytes > 0)
        {
            if (incoming.Remove(il.Offset, out var other))
            {
                if (stack != null && stack != other) return false;
                stack = other;
            }
            if (stack == null) return false;
            var op = (ILOpCode)il.ReadByte();
            switch (op)
            {
                case >= ILOpCode.Ldarg_0 and <= ILOpCode.Ldarg_3:
                case ILOpCode.Ldarg_s:
                    int index = op == ILOpCode.Ldarg_s ? il.ReadByte() : op - ILOpCode.Ldarg_0;
                    if (index >= args.Length) return false;
                    stack += args[index];
                    break;
                case >= ILOpCode.Ldc_i4_m1 and <= ILOpCode.Ldc_i4_8:
                case ILOpCode.Ldc_i4_s:
                case ILOpCode.Ldc_i4:
                    if (op == ILOpCode.Ldc_i4_s) il.ReadByte();
                    if (op == ILOpCode.Ldc_i4) il.ReadInt32();
                    stack += 'i';
                    break;
                case ILOpCode.Ldc_i8:
                    il.ReadInt64();
                    stack += 'l';
                    break;
                case ILOpCode.Ldstr:
                    int token = il.ReadInt32();
                    if (token >> 24 != 0x70) return false;
                    metadata.GetUserString(MetadataTokens.UserStringHandle(token & 0xffffff));
                    stack += 's';
                    break;
                case ILOpCode.Add or ILOpCode.Sub or ILOpCode.Mul or ILOpCode.And or ILOpCode.Or or ILOpCode.Xor:
                    if (stack.Length < 2 || stack[^1] == 's' || stack[^1] != stack[^2]) return false;
                    stack = stack[..^1];
                    break;
                case ILOpCode.Br_s or ILOpCode.Brtrue_s or ILOpCode.Brfalse_s:
                case ILOpCode.Br or ILOpCode.Brtrue or ILOpCode.Brfalse:
                    bool unconditional = op is ILOpCode.Br_s or ILOpCode.Br;
                    if (!unconditional)
                    {
                        if (stack.Length == 0 || stack[^1] == 's') return false;
                        stack = stack[..^1];
                    }
                    int delta = op.GetBranchOperandSize() == 1 ? il.ReadSByte() : il.ReadInt32();
                    if (delta < 0 || delta >= il.RemainingBytes) return false;
                    int offset = il.Offset + delta;
                    if (incoming.TryGetValue(offset, out var seen) && seen != stack) return false;
                    incoming[offset] = stack;
                    if (unconditional) stack = null;
                    break;
                case ILOpCode.Ret:
                    if (stack.Length != 1 || stack[0] != result) return false;
                    stack = null;
                    break;
                default:
                    return false;
            }
            if (stack?.Length > maxStack) return false;
        }
        return stack == null && incoming.Count == 0;
    }
}
