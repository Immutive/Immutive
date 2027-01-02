using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;

namespace Immutive.SemanticsAnalysis;

// Trusted Roslyn output. Bind identity, dependencies and evidence to one immutable
// snapshot. Never load the target into the runtime or execute its initializers.
internal sealed partial class IlModule
{
    private readonly ImmutableArray<byte> image;
    internal string Identity { get; }
    internal string Version { get; }

    // Rejection is also an observation about a specific immutable input.
    // Keep its digest without accepting the module or retaining rejected bytes.
    internal static (IlModule? Image, string? Error, string Version) Snapshot(byte[]? bytes, IlModule? prior)
    {
        if (bytes == null) return (null, null, "");
        if (prior != null && prior.Matches(bytes)) return (prior, null, prior.Version);
        return Capture(bytes, storedIL: false);
    }

    // Only the dedicated storage reader can opt into this model. Its module
    // is never supplied as a prior snapshot to AnalysisSession.Update.
    internal static (IlModule? Image, string? Error, string Version) StoredIL(byte[] bytes) =>
        Capture(bytes, storedIL: true);

    private static (IlModule? Image, string? Error, string Version) Capture(byte[] bytes, bool storedIL)
    {
        var snapshot = ImmutableArray.CreateRange(bytes);
        string version = Convert.ToHexStringLower(SHA256.HashData(snapshot.AsSpan()));
        try
        {
            return (new IlModule(snapshot, version, storedIL), null, version);
        }
        catch (Exception ex) when (ex is BadImageFormatException or Unsupported or ArgumentException)
        {
            return (null, ex.Message, version);
        }
    }

    private IlModule(ImmutableArray<byte> snapshot, string version, bool storedIL)
    {
        image = snapshot;
        Version = version;
        using var pe = new PEReader(image);
        if (!pe.HasMetadata || pe.PEHeaders.CorHeader is not { } header)
            throw new Unsupported("Expected a managed IL image");
        if (!header.Flags.HasFlag(CorFlags.ILOnly) || header.ManagedNativeHeaderDirectory.Size != 0)
        {
            if (!storedIL) throw new Unsupported("Expected a managed IL image");
            if (!HasStoredILContainer(pe, header))
                throw new Unsupported("Expected IL or a supported ReadyToRun image with stored CIL");
        }
        var md = pe.GetMetadataReader();
        if (!md.IsAssembly || md.AssemblyFiles.Count != 0)
            throw new Unsupported("Expected a single-module assembly");
        var assembly = md.GetAssemblyDefinition();
        if ((assembly.Flags & (AssemblyFlags.Retargetable | AssemblyFlags.ContentTypeMask)) != 0)
            throw new Unsupported("Unsupported assembly identity");
        Identity = new AssemblyIdentity(md.GetString(assembly.Name), assembly.Version, md.GetString(assembly.Culture),
            md.GetBlobContent(assembly.PublicKey), hasPublicKey: !assembly.PublicKey.IsNil).GetDisplayName();
    }

    // Compare against the private snapshot, never the previous caller's array.
    internal bool Matches(ReadOnlySpan<byte> bytes) => image.AsSpan().SequenceEqual(bytes);

    internal Body? Resolve(string key, CancellationToken token, bool external = false, bool words = false,
        bool afterInitialization = false, bool predicate = false)
    {
        token.ThrowIfCancellationRequested();
        using var pe = new PEReader(image);
        var md = pe.GetMetadataReader();
        if (HasAttribute(md, md.GetAssemblyDefinition().GetCustomAttributes(), "ReferenceAssemblyAttribute"))
            throw new Unsupported($"{key}: reference assembly has no implementation");
        if (HasInitializer(md, md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1))))
            throw new Unsupported($"{key}: module initializer");

        int separator = key.LastIndexOf('.');
        if (separator <= 0) return null;
        string typeName = key[..separator];
        int dot = typeName.LastIndexOf('.');
        string name = typeName[(dot + 1)..];
        string ns = dot < 0 ? "" : typeName[..dot];
        if (dot == 0 || name.Length == 0) return null;
        var selector = MethodSelector.Parse(key[(separator + 1)..], words);
        foreach (var handle in md.TypeDefinitions)
        {
            token.ThrowIfCancellationRequested();
            var type = md.GetTypeDefinition(handle);
            // Match metadata strings in place. Only ordinary top-level type
            // names produced by the C# compiler can be selected here.
            if (type.IsNested || !md.StringComparer.Equals(type.Name, name) ||
                !md.StringComparer.Equals(type.Namespace, ns)) continue;
            MethodDefinitionHandle selected = default;
            foreach (var candidate in type.GetMethods())
            {
                var declaration = md.GetMethodDefinition(candidate);
                if (!md.StringComparer.Equals(declaration.Name, selector.Name) || !selector.Matches(md, declaration, predicate)) continue;
                if (!selected.IsNil) throw new Unsupported($"{key}: overloaded method");
                selected = candidate;
            }
            if (selected.IsNil) return null;
            bool initializer = HasInitializer(md, type);
            if (initializer && !afterInitialization) throw new Unsupported($"{key}: type initializer");
            if (afterInitialization && (!words || external || !initializer))
                throw new Unsupported($"{key}: expected a type initializer on the selected IL entry");
            var definition = md.GetMethodDefinition(selected);
            if (external && ((definition.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Public ||
                (type.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public))
                throw new Unsupported($"{key}: external target is not public");
            var (byRef, kind, typeCode) = Parameters(md, definition, key, words, predicate);
            var body = pe.GetMethodBody(definition.RelativeVirtualAddress);
            if (!body.ExceptionRegions.IsEmpty) throw new Unsupported($"{key}: exception handlers");
            var booleanLocals = Locals(md, body, key, typeCode);
            var code = IlDecoder.Decode(md, body.GetILReader(), key, byRef, booleanLocals, token, words ? kind : null);
            if (afterInitialization && code.Any(op => op.Code == Op.Call))
                throw new Unsupported($"{key}: initialized entry must be a leaf");
            return new Body(key, Version, byRef, booleanLocals.Length, code, kind, words ? booleanLocals : null,
                afterInitialization ? new(Identity, TypeName(md, type), Version) : null, predicate);
        }
        return null;
    }

    internal static Instruction Call(MetadataReader md, int token, string location, WordKind? caller)
    {
        var handle = MetadataTokens.EntityHandle(token);
        if (caller == null && handle.Kind == HandleKind.MemberReference &&
            ClampContract.Matches(md, (MemberReferenceHandle)handle))
            return new(Op.Clamp, location);
        if (handle.Kind != HandleKind.MethodDefinition)
            throw new Unsupported($"{location}: external or generic call");
        var method = md.GetMethodDefinition((MethodDefinitionHandle)handle);
        var type = md.GetTypeDefinition(method.GetDeclaringType());
        string name = md.GetString(method.Name);
        if (type.IsNested || name.Contains('.')) throw new Unsupported($"{location}: unsupported call target");
        string key = $"{TypeName(md, type)}.{name}";
        var (byRef, kind, _) = Parameters(md, method, location, caller.HasValue);
        if (caller.HasValue && kind != caller)
            throw new Unsupported($"{location}: call changes word kind");
        if (caller.HasValue || type.GetMethods().Any(other => other != (MethodDefinitionHandle)handle &&
            md.StringComparer.Equals(md.GetMethodDefinition(other).Name, name)))
            key = MethodSelector.Qualify(key, byRef, kind);
        return new Instruction(Op.Call, location, Target: key, Shape: new string(byRef.Select(r => r ? 'r' : 'v').ToArray()));
    }

    private static string TypeName(MetadataReader md, TypeDefinition type) =>
        type.Namespace.IsNil ? md.GetString(type.Name) : $"{md.GetString(type.Namespace)}.{md.GetString(type.Name)}";

    private static bool HasInitializer(MetadataReader md, TypeDefinition type) =>
        type.GetMethods().Any(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, ".cctor"));

    private static bool HasAttribute(MetadataReader md, CustomAttributeHandleCollection attributes, string name)
    {
        foreach (var attribute in attributes)
        {
            var constructor = md.GetCustomAttribute(attribute).Constructor;
            var owner = constructor.Kind == HandleKind.MethodDefinition
                ? md.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType()
                : md.GetMemberReference((MemberReferenceHandle)constructor).Parent;
            if (owner.Kind == HandleKind.TypeReference && md.StringComparer.Equals(md.GetTypeReference((TypeReferenceHandle)owner).Name, name) ||
                owner.Kind == HandleKind.TypeDefinition && md.StringComparer.Equals(md.GetTypeDefinition((TypeDefinitionHandle)owner).Name, name))
                return true;
        }
        return false;
    }

    // ECMA-335 II.23.2.1. Word methods take the same type as the return,
    // optionally by reference. Predicates take exactly one by-value word.
    private static (bool[] ByRef, WordKind Kind, SignatureTypeCode Type) Parameters(
        MetadataReader md, MethodDefinition method, string location, bool words, bool predicate = false)
    {
        const MethodImplAttributes optimization = MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization |
            MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization;
        if (method.RelativeVirtualAddress == 0 || !method.Attributes.HasFlag(MethodAttributes.Static) ||
            (method.Attributes & (MethodAttributes.Virtual | MethodAttributes.PinvokeImpl | MethodAttributes.SpecialName)) != 0 ||
            (method.ImplAttributes & ~optimization) != 0 ||
            md.GetTypeDefinition(method.GetDeclaringType()).GetGenericParameters().Count != 0 ||
            HasAttribute(md, method.GetCustomAttributes(), "UnmanagedCallersOnlyAttribute"))
            throw new Unsupported($"{location}: expected an ordinary managed static method");

        var signature = md.GetBlobReader(method.Signature);
        if (signature.ReadSignatureHeader().RawValue != 0 ||
            method.GetParameters().Any(p => (md.GetParameter(p).Attributes & (ParameterAttributes.In | ParameterAttributes.Out)) != 0))
            throw new Unsupported($"{location}: unsupported method signature");
        int count = signature.ReadCompressedInteger();
        var type = signature.ReadSignatureTypeCode();
        if (predicate)
        {
            if (!words || type != SignatureTypeCode.Boolean || count != 1)
                throw new Unsupported($"{location}: expected bool with one integer parameter");
            type = signature.ReadSignatureTypeCode();
        }
        var kind = type switch
        {
            SignatureTypeCode.Int32 => WordKind.Int32,
            SignatureTypeCode.UInt32 when words => WordKind.UInt32,
            SignatureTypeCode.Int64 when words => WordKind.Int64,
            SignatureTypeCode.UInt64 when words => WordKind.UInt64,
            _ when predicate => throw new Unsupported($"{location}: expected one by-value integer"),
            _ => throw new Unsupported(words ? $"{location}: expected word return" : $"{location}: expected int return")
        };
        var byRef = new bool[count];
        for (int i = predicate ? 1 : 0; i < count; i++)
        {
            var parameter = signature.ReadSignatureTypeCode();
            byRef[i] = parameter == SignatureTypeCode.ByReference;
            if ((byRef[i] ? signature.ReadSignatureTypeCode() : parameter) != type)
                throw new Unsupported(words ? $"{location}: parameter differs from {kind} return"
                    : $"{location}: expected int or ref int parameter");
        }
        if (signature.RemainingBytes != 0) throw new Unsupported($"{location}: trailing parameter data");
        return (byRef, kind, type);
    }

    private static bool[] Locals(MetadataReader md, MethodBodyBlock body, string key, SignatureTypeCode type)
    {
        if (body.LocalSignature.IsNil) return [];
        var signature = md.GetBlobReader(md.GetStandaloneSignature(body.LocalSignature).Signature);
        if (!body.LocalVariablesInitialized || signature.ReadSignatureHeader().Kind != SignatureKind.LocalVariables)
            throw new Unsupported($"{key}: expected initialized locals");
        var booleanLocals = new bool[signature.ReadCompressedInteger()];
        for (int i = 0; i < booleanLocals.Length; i++)
        {
            // Debug builds store comparison results in bool temporaries.
            // Their canonical 0/1 values use I4 on the stack. Reject ldloca on bool.
            var local = signature.ReadSignatureTypeCode();
            booleanLocals[i] = local == SignatureTypeCode.Boolean;
            if (!booleanLocals[i] && local != type)
                throw new Unsupported($"{key}: unsupported local type");
        }
        if (signature.RemainingBytes != 0) throw new Unsupported($"{key}: trailing local data");
        return booleanLocals;
    }
}
