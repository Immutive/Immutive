using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

internal sealed partial class IlModule
{
    // Reference assemblies and old source bindings can describe a different
    // class even when the replacement DLL has the same assembly identity.
    // Check signature-only uses too, without relying on seeing a remote call.
    internal void CheckHeapTypes(string[] names, CancellationToken token, Action<int> charge)
    {
        using var pe = new PEReader(image);
        var md = pe.GetMetadataReader();
        if (HasAttribute(md, md.GetAssemblyDefinition().GetCustomAttributes(), "ReferenceAssemblyAttribute") ||
            HasInitializer(md, md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1))))
            throw new Unsupported("Expected implementation types without module initialization");
        var reader = new HeapReader(this, md, pe, token, null, charge);
        foreach (string name in names)
        {
            int dot = name.LastIndexOf('.');
            string ns = dot < 0 ? "" : name[..dot], simple = name[(dot + 1)..];
            TypeDefinitionHandle match = default;
            int scanned = 0;
            foreach (var handle in md.TypeDefinitions)
            {
                if ((scanned++ & 63) == 0) charge(1);
                var type = md.GetTypeDefinition(handle);
                if (type.IsNested || !md.StringComparer.Equals(type.Name, simple) ||
                    !md.StringComparer.Equals(type.Namespace, ns)) continue;
                if (!match.IsNil || (type.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public ||
                    type.Attributes.HasFlag(TypeAttributes.Abstract) || type.BaseType.Kind != HandleKind.TypeReference)
                    throw new Unsupported($"Ambiguous, inaccessible or unsupported implementation type: {name}");
                match = handle;
            }
            if (match.IsNil || reader.Class(match, name) != name)
                throw new Unsupported($"Missing implementation type: {name}");
        }
    }

    internal int? SelectHeapToken(string key, CancellationToken token, Action<int>? charge = null)
    {
        token.ThrowIfCancellationRequested();
        using var pe = new PEReader(image);
        var selected = SelectHeap(pe.GetMetadataReader(), key, token, charge);
        return selected.IsNil ? null : MetadataTokens.GetToken(selected);
    }

    // Identify the declaration without consulting its body, return type,
    // visibility or initializers. The receiver has no signature slot of its
    // own, so check its class against the actual declaring TypeDef.
    private static MethodDefinitionHandle SelectHeap(
        MetadataReader md, string key, CancellationToken token, Action<int>? charge, bool overrideEntry = false)
    {
        var (owner, name, parameters, instance) = HeapKey.Parse(key);
        int dot = owner.LastIndexOf('.');
        string ns = dot < 0 ? "" : owner[..dot], typeName = owner[(dot + 1)..];
        MethodDefinitionHandle selected = default;
        int scanned = 0;
        foreach (var handle in md.TypeDefinitions)
        {
            Scan();
            var type = md.GetTypeDefinition(handle);
            if (type.IsNested || !md.StringComparer.Equals(type.Name, typeName) ||
                !md.StringComparer.Equals(type.Namespace, ns)) continue;
            foreach (var candidate in type.GetMethods())
            {
                Scan();
                var declaration = md.GetMethodDefinition(candidate);
                if (!md.StringComparer.Equals(declaration.Name, name)) continue;
                charge?.Invoke(1);
                // A bare name must be unique even among unsupported overloads.
                if (parameters != null && !Matches(declaration)) continue;
                if (!selected.IsNil) throw new Unsupported($"{key}: overloaded method");
                selected = candidate;
            }
        }
        if (selected.IsNil) return default;
        var method = md.GetMethodDefinition(selected);
        if (overrideEntry)
        {
            var type = md.GetTypeDefinition(method.GetDeclaringType());
            if (!instance || !type.Attributes.HasFlag(TypeAttributes.Sealed) ||
                type.Attributes.HasFlag(TypeAttributes.Abstract) || method.Attributes.HasFlag(MethodAttributes.NewSlot) ||
                type.GetMethodImplementations().Count != 0)
                throw new Unsupported($"{key}: expected an ordinary override on a sealed class");
        }
        if (parameters == null && (instance || !Matches(method)) ||
            method.Attributes.HasFlag(MethodAttributes.Static) == instance ||
            method.Attributes.HasFlag(MethodAttributes.Virtual) != overrideEntry ||
            method.Attributes.HasFlag(MethodAttributes.Abstract) ||
            method.Attributes.HasFlag(MethodAttributes.SpecialName) && !IsGetter(md, selected, token, charge) ||
            instance && !HeapReader.ReceiverType(md, method.GetDeclaringType(), owner) ||
            method.GetParameters().Any(p =>
                (md.GetParameter(p).Attributes & (ParameterAttributes.In | ParameterAttributes.Out)) != 0))
            throw new Unsupported($"{key}: unsupported method signature");
        return selected;

        void Scan()
        {
            token.ThrowIfCancellationRequested();
            if ((scanned++ & 63) == 0) charge?.Invoke(1);
        }

        bool Matches(MethodDefinition candidate)
        {
            var blob = md.GetBlobReader(candidate.Signature);
            if (blob.ReadSignatureHeader().RawValue != (instance ? 0x20 : 0)) return false;
            int count = blob.ReadCompressedInteger();
            if (parameters != null && count != parameters.Length) return false;
            charge?.Invoke(count);
            var args = candidate.DecodeSignature(HeapParameterNames.Instance, null).ParameterTypes;
            for (int i = 0; i < args.Length; i++)
                if (args[i].Name == null || parameters != null && parameters[i] != args[i].Name) return false;
            // An extern alias can introduce a second N.Box alongside a local
            // N.Box. Never let filtering to TypeDefs silently select one.
            if (args.Any(p => p.External)) throw new Unsupported($"{key}: external or ambiguous parameter type");
            return true;
        }
    }

    // MethodSemantics binds a getter to a property. A name prefix or
    // SpecialName alone is insufficient, even for a parameterless method.
    private static bool IsGetter(MetadataReader md, MethodDefinitionHandle handle,
        CancellationToken token, Action<int>? charge)
    {
        var method = md.GetMethodDefinition(handle);
        string name = md.GetString(method.Name);
        if (method.Attributes.HasFlag(MethodAttributes.Static) ||
            !name.StartsWith("get_", StringComparison.Ordinal)) return false;
        var signature = md.GetBlobReader(method.Signature);
        if (signature.ReadByte() != 0x20 || signature.ReadCompressedInteger() != 0) return false;
        foreach (var propertyHandle in md.GetTypeDefinition(method.GetDeclaringType()).GetProperties())
        {
            token.ThrowIfCancellationRequested();
            charge?.Invoke(1);
            var property = md.GetPropertyDefinition(propertyHandle);
            if (property.GetAccessors().Getter != handle) continue;
            var declaration = md.GetBlobReader(property.Signature);
            return md.StringComparer.Equals(property.Name, name[4..]) &&
                declaration.ReadByte() == 0x28 && declaration.ReadCompressedInteger() == 0 &&
                declaration.ReadBytes(declaration.RemainingBytes).AsSpan()
                    .SequenceEqual(signature.ReadBytes(signature.RemainingBytes));
        }
        return false;
    }

    private readonly record struct HeapParameter(string? Name, bool External = false);

    // Decode even an unsupported result so it cannot disambiguate overloads.
    // Only the primitive I4 and STRING tags denote int and string.
    private sealed class HeapParameterNames : ISignatureTypeProvider<HeapParameter, object?>
    {
        internal static readonly HeapParameterNames Instance = new();
        public HeapParameter GetPrimitiveType(PrimitiveTypeCode code) => code switch
        {
            PrimitiveTypeCode.Int32 => new("int"),
            PrimitiveTypeCode.String => new("string"),
            _ => default
        };
        public HeapParameter GetSZArrayType(HeapParameter item) => item.Name == "int" ? new("int[]") : default;
        public HeapParameter GetByReferenceType(HeapParameter item) => item.Name == "int" ? new("ref int") : default;

        public HeapParameter GetTypeFromDefinition(MetadataReader md, TypeDefinitionHandle handle, byte kind)
        {
            var type = md.GetTypeDefinition(handle);
            if (kind != (byte)SignatureTypeKind.Class || type.IsNested || type.GetGenericParameters().Count != 0)
                return default;
            string name = TypeName(md, type);
            return HeapKey.Reserved(name) ? default : new(name);
        }

        public HeapParameter GetTypeFromReference(MetadataReader md, TypeReferenceHandle handle, byte kind)
        {
            var type = md.GetTypeReference(handle);
            if (type.ResolutionScope.Kind == HandleKind.TypeReference) return default;
            string name = md.GetString(type.Name);
            if (!type.Namespace.IsNil) name = md.GetString(type.Namespace) + "." + name;
            return HeapKey.Reserved(name) ? default : new(name, External: true);
        }

        public HeapParameter GetArrayType(HeapParameter item, ArrayShape shape) => default;
        public HeapParameter GetFunctionPointerType(MethodSignature<HeapParameter> signature) => default;
        public HeapParameter GetGenericInstantiation(HeapParameter type, ImmutableArray<HeapParameter> args) => default;
        public HeapParameter GetGenericMethodParameter(object? context, int index) => default;
        public HeapParameter GetGenericTypeParameter(object? context, int index) => default;
        public HeapParameter GetModifiedType(HeapParameter modifier, HeapParameter type, bool required) => default;
        public HeapParameter GetPinnedType(HeapParameter item) => default;
        public HeapParameter GetPointerType(HeapParameter item) => default;
        public HeapParameter GetTypeFromSpecification(
            MetadataReader md, object? context, TypeSpecificationHandle handle, byte kind) => default;
    }
}
