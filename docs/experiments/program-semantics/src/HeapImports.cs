using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;

namespace Immutive.SemanticsAnalysis;

internal sealed partial class IlModule
{
    // Single-consumer immutable image. Publish the index only after a complete
    // scan. Nested types, forwarders and generic instantiations are not aliases.
    private Dictionary<string, TypeDefinitionHandle>? heapDefinitions;

    private TypeDefinitionHandle FindHeapType(string name, Action<int>? charge)
    {
        if (heapDefinitions == null)
        {
            using var pe = new PEReader(image);
            var md = pe.GetMetadataReader();
            var index = new Dictionary<string, TypeDefinitionHandle>(StringComparer.Ordinal);
            foreach (var handle in md.TypeDefinitions)
            {
                charge?.Invoke(1);
                var type = md.GetTypeDefinition(handle);
                if (!type.IsNested && !index.TryAdd(TypeName(md, type), handle))
                    throw new Unsupported("Ambiguous top-level type declarations");
            }
            heapDefinitions = index;
        }
        charge?.Invoke(1);
        return heapDefinitions.GetValueOrDefault(name);
    }

    private static void CheckImplementation(MetadataReader md, string site)
    {
        if (HasAttribute(md, md.GetAssemblyDefinition().GetCustomAttributes(), "ReferenceAssemblyAttribute"))
            throw new Unsupported($"{site}: reference assembly has no implementation");
        if (HasInitializer(md, md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1))))
            throw new Unsupported($"{site}: module initializer");
    }

    // A reader can consult one other image, never the host's load context.
    // Both PE readers live only while decoding a single body or class chain.
    private HeapReader Reader(MetadataReader md, PEReader pe, CancellationToken token, string? initializedType,
        Action<int>? charge, HashSet<TypeInitialization>? prerequisites, IlModule? dependency,
        PEReader? other, IlModule? primary)
    {
        HeapReader? imports = dependency == null ? null : new HeapReader(dependency, other!.GetMetadataReader(),
            other!, token, null, charge, prerequisites, primary: this);
        return new HeapReader(this, md, pe, token, initializedType, charge, prerequisites, primary, imports);
    }

    private sealed partial class HeapReader
    {
        private IlModule Image => imageOwner;
        private string Identity => imageOwner.Identity;
        private readonly HashSet<AssemblyReferenceHandle> checkedAssemblies = [];

        private void CheckReference(MetadataReader caller, AssemblyReferenceHandle scope, string site)
        {
            if (checkedAssemblies.Contains(scope)) return;
            var reference = caller.GetAssemblyReference(scope);
            if ((reference.Flags & (AssemblyFlags.Retargetable | AssemblyFlags.ContentTypeMask)) != 0)
                throw new Unsupported($"{site}: unsupported assembly reference");
            var key = caller.GetBlobContent(reference.PublicKeyOrToken);
            bool full = reference.Flags.HasFlag(AssemblyFlags.PublicKey);
            var identity = new AssemblyIdentity(caller.GetString(reference.Name), reference.Version,
                caller.GetString(reference.Culture), key, hasPublicKey: full);
            if (identity.GetDisplayName() != Identity || full &&
                !key.AsSpan().SequenceEqual(md.GetBlobBytes(md.GetAssemblyDefinition().PublicKey)))
                throw new Unsupported($"{site}: no exact implementation for {identity.GetDisplayName()}");
            CheckImplementation(md, site);
            checkedAssemblies.Add(scope);
        }

        private string Import(MetadataReader caller, EntityHandle handle, string site, int depth = 0)
        {
            if (handle.Kind != HandleKind.TypeReference || handle.IsNil)
                throw new Unsupported($"{site}: expected a class reference");
            var type = caller.GetTypeReference((TypeReferenceHandle)handle);
            if (type.ResolutionScope.Kind != HandleKind.AssemblyReference)
                throw new Unsupported($"{site}: expected an assembly-scoped class");
            CheckReference(caller, (AssemblyReferenceHandle)type.ResolutionScope, site);
            string name = caller.GetString(type.Name);
            if (!type.Namespace.IsNil) name = caller.GetString(type.Namespace) + "." + name;
            var definition = imageOwner.FindHeapType(name, charge);
            if (definition.IsNil) throw new Unsupported($"{site}: missing implementation of {name}");
            var target = md.GetTypeDefinition(definition);
            if ((target.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public ||
                depth > 0 && target.Attributes.HasFlag(TypeAttributes.Sealed))
                throw new Unsupported($"{site}: inaccessible or invalid base type {name}");
            return Class(definition, site, depth);
        }

        // Decode the MemberRef in the caller's token space. Resolve and decode
        // the MethodDef in the defining image. In particular, return-type
        // tokens need not agree numerically, and are not overload selectors.
        private HeapInstruction ImportedCall(MemberReferenceHandle handle, string site, ILOpCode op)
        {
            var member = md.GetMemberReference(handle);
            string owner = imports!.Import(md, member.Parent, site);
            var blob = md.GetBlobReader(member.Signature);
            bool instance = blob.ReadSignatureHeader().RawValue switch
            {
                0 => false, 0x20 => true,
                _ => throw new Unsupported($"{site}: unsupported external calling convention")
            };
            string name = md.GetString(member.Name);
            if (name.Contains('.') || !instance && op == ILOpCode.Callvirt)
                throw new Unsupported($"{site}: unsupported external member");
            int count = blob.ReadCompressedInteger();
            string result = ValueType(ref blob, site, result: true);
            var parameters = Slots(ref blob, count, site);
            if (instance) parameters = [owner, .. parameters];
            string key = HeapKey.Format($"{owner}.{name}", parameters, instance);
            return imports.BindImport(key, result, parameters, site, op);
        }

        private HeapInstruction BindImport(string key, string result, string[] parameters, string site, ILOpCode op)
        {
            var definition = SelectHeap(md, key, token, charge);
            if (definition.IsNil || (md.GetMethodDefinition(definition).Attributes & MethodAttributes.MemberAccessMask)
                != MethodAttributes.Public)
                throw new Unsupported($"{site}: missing or inaccessible public target {key}");
            var call = Call(definition, site, op);
            if (call.Type != result || !parameters.SequenceEqual(call.Parameters!))
                throw new Unsupported($"{site}: incompatible implementation signature {key}");
            return call with { Assembly = Identity };
        }
    }
}
