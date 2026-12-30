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
        if (module.GetMethods().Select(reader.GetMethodDefinition).Any(m => reader.StringComparer.Equals(m.Name, ".cctor")) ||
            !SafeInitializer(pe, reader, types[0])) return "initializer";
        var matches = methods.Where(m => reader.StringComparer.Equals(m.Name, method)).Take(2).ToArray();
        if (matches.Length != 1) return "method";
        var target = matches[0];
        var calls = new Calls(pe, reader, target.GetDeclaringType());
        var status = calls.Verify(target, 0, out var parameters, out _);
        if (status != "within-subset") return status;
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

    // Permit just an implicit allocation of a fieldless nested class stored in
    // one private readonly slot. This proves nothing about calls on that value.
    internal static bool SafeInitializer(PEReader pe, MetadataReader md, TypeDefinition type)
    {
        var initializers = type.GetMethods().Select(md.GetMethodDefinition)
            .Where(m => md.StringComparer.Equals(m.Name, ".cctor")).Take(2).ToArray();
        if (initializers.Length == 0) return true;
        if (initializers.Length != 1 || (type.Attributes & TypeAttributes.BeforeFieldInit) == 0) return false;
        var init = initializers[0];
        if (init.ImplAttributes != MethodImplAttributes.IL || init.RelativeVirtualAddress == 0) return false;
        var body = pe.GetMethodBody(init.RelativeVirtualAddress);
        var il = body.GetILReader();
        if (!body.LocalSignature.IsNil || !body.ExceptionRegions.IsEmpty || il.Length != 11 ||
            il.ReadByte() != (byte)ILOpCode.Newobj ||
            MetadataTokens.EntityHandle(il.ReadInt32()) is not { Kind: HandleKind.MethodDefinition } target ||
            il.ReadByte() != (byte)ILOpCode.Stsfld ||
            MetadataTokens.EntityHandle(il.ReadInt32()) is not { Kind: HandleKind.FieldDefinition } slot ||
            il.ReadByte() != (byte)ILOpCode.Ret) return false;

        var ctor = md.GetMethodDefinition((MethodDefinitionHandle)target);
        var owner = ctor.GetDeclaringType();
        var helper = md.GetTypeDefinition(owner);
        var field = md.GetFieldDefinition((FieldDefinitionHandle)slot);
        if (field.GetDeclaringType() != init.GetDeclaringType() ||
            field.Attributes != (FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.InitOnly) ||
            helper.GetDeclaringType() != init.GetDeclaringType() ||
            helper.Attributes != (TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit) ||
            helper.GetGenericParameters().Count != 0 || helper.GetFields().Count != 0 ||
            helper.GetMethodImplementations().Count != 0 ||
            helper.GetMethods().Select(md.GetMethodDefinition).Any(m => md.StringComparer.Equals(m.Name, ".cctor") ||
                md.StringComparer.Equals(m.Name, "Finalize")) ||
            !MatchesSlot(md, field, owner, helper)) return false;

        // Exact instance void() constructor: ldarg.0; call System.Object..ctor; ret.
        if (helper.BaseType.Kind != HandleKind.TypeReference ||
            !md.StringComparer.Equals(ctor.Name, ".ctor") || ctor.GetCustomAttributes().Count != 0 ||
            ctor.ImplAttributes != MethodImplAttributes.IL || ctor.RelativeVirtualAddress == 0 ||
            !EmptySignature(md, ctor.Signature)) return false;
        var baseType = md.GetTypeReference((TypeReferenceHandle)helper.BaseType);
        if (!md.StringComparer.Equals(baseType.Name, "Object") || !md.StringComparer.Equals(baseType.Namespace, "System") ||
            baseType.ResolutionScope.Kind != HandleKind.AssemblyReference) return false;
        var core = md.GetAssemblyReference((AssemblyReferenceHandle)baseType.ResolutionScope);
        if (!core.Culture.IsNil || core.Flags != 0 ||
            core.Version.ToString() is not ("10.0.0.0" or "11.0.0.0") ||
            (md.GetString(core.Name), Convert.ToHexString(md.GetBlobBytes(core.PublicKeyOrToken))) is not
                (("System.Runtime", "B03F5F7F11D50A3A") or ("System.Private.CoreLib", "7CEC85D7BEA7798E"))) return false;
        body = pe.GetMethodBody(ctor.RelativeVirtualAddress);
        il = body.GetILReader();
        if (!body.LocalSignature.IsNil || !body.ExceptionRegions.IsEmpty || il.Length != 7 ||
            il.ReadByte() != (byte)ILOpCode.Ldarg_0 || il.ReadByte() != (byte)ILOpCode.Call ||
            MetadataTokens.EntityHandle(il.ReadInt32()) is not { Kind: HandleKind.MemberReference } reference ||
            il.ReadByte() != (byte)ILOpCode.Ret) return false;
        var call = md.GetMemberReference((MemberReferenceHandle)reference);
        return call.Parent == helper.BaseType && md.StringComparer.Equals(call.Name, ".ctor") &&
            EmptySignature(md, call.Signature);
    }

    private static bool EmptySignature(MetadataReader md, BlobHandle signature) =>
        md.GetBlobBytes(signature) is [0x20, 0, 1];

    private static bool MatchesSlot(MetadataReader md, FieldDefinition field, TypeDefinitionHandle owner, TypeDefinition helper)
    {
        var sig = md.GetBlobReader(field.Signature);
        if (sig.ReadSignatureHeader().Kind != SignatureKind.Field) return false;
        // Require exactly the class type or an interface the class implements.
        var code = sig.ReadByte();
        if (code == (byte)SignatureTypeKind.Class)
            return sig.ReadTypeHandle() == owner && sig.RemainingBytes == 0;
        if (code != (byte)SignatureTypeCode.GenericTypeInstance) return false;
        sig.Offset--;
        var storage = sig.ReadBytes(sig.RemainingBytes);
        foreach (var handle in helper.GetInterfaceImplementations())
        {
            var contract = md.GetInterfaceImplementation(handle).Interface;
            if (contract.Kind == HandleKind.TypeSpecification &&
                storage.AsSpan().SequenceEqual(md.GetBlobBytes(md.GetTypeSpecification((TypeSpecificationHandle)contract).Signature)))
                return true;
        }
        return false;
    }

    // Never resolve a method by name at an IL call. Only local MethodDef
    // tokens on this very same static class can share its initialization check.
    private sealed class Calls(PEReader pe, MetadataReader reader, TypeDefinitionHandle owner)
    {
        // Bound the expanded call graph, including repeated paths and cycles.
        private int remaining = 32;

        internal string Verify(MethodDefinition target, int depth, out SignatureTypeCode[] parameters, out char result)
        {
            parameters = [];
            result = '?';
            var visibility = target.Attributes & MethodAttributes.MemberAccessMask;
            if (visibility != MethodAttributes.Public && (depth == 0 ||
                    visibility is not (MethodAttributes.Private or MethodAttributes.Assembly)) ||
                target.Attributes != (visibility | MethodAttributes.Static | MethodAttributes.HideBySig) ||
                target.ImplAttributes != MethodImplAttributes.IL || target.GetGenericParameters().Count != 0 ||
                target.RelativeVirtualAddress == 0) return "method";

            // Accept only default, by-value signatures without custom modifiers.
            var signature = reader.GetBlobReader(target.Signature);
            if (signature.ReadByte() != 0) return "signature";
            int count = signature.ReadCompressedInteger();
            if (count > 16 || signature.RemainingBytes != count + 1) return "signature";
            result = Scalar(signature.ReadSignatureTypeCode());
            parameters = new SignatureTypeCode[count];
            for (int i = 0; i < count; i++) parameters[i] = signature.ReadSignatureTypeCode();
            var args = Array.ConvertAll(parameters, Scalar);
            if (result == '?' || args.Contains('?')) return "signature";
            var body = pe.GetMethodBody(target.RelativeVirtualAddress);
            if (!body.LocalSignature.IsNil || !body.ExceptionRegions.IsEmpty ||
                body.MaxStack > 32 || body.Size > 4096) return "body";
            return Check(reader, body.GetILReader(), args, result, body.MaxStack, this, depth)
                ? "within-subset" : "operation";
        }

        internal bool Apply(int token, int depth, ref string stack)
        {
            if (depth >= 8 || --remaining < 0 || token >> 24 != 0x06) return false;
            var called = reader.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(token & 0xffffff));
            if (called.GetDeclaringType() != owner || called.GetCustomAttributes().Count != 0 ||
                Verify(called, depth + 1, out var parameters, out var result) != "within-subset" ||
                stack.Length < parameters.Length) return false;
            int offset = stack.Length - parameters.Length;
            for (int i = 0; i < parameters.Length; i++)
                if (stack[offset + i] != Scalar(parameters[i])) return false;
            stack = stack[..offset] + result;
            return true;
        }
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
    private static bool Check(MetadataReader metadata, BlobReader il, char[] args, char result, int maxStack,
        Calls calls, int depth)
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
                case ILOpCode.Call:
                    if (!calls.Apply(il.ReadInt32(), depth, ref stack)) return false;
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
