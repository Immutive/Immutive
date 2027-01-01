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

        // A grant belongs to this ordered pair of images. Never cache it on
        // the library alone, and never infer it from an internal call there.
        private bool? friend;

        private bool IsFriend(MetadataReader caller) => friend ??= GrantsAccessTo(caller);

        private bool GrantsAccessTo(MetadataReader caller)
        {
            var owner = md.GetAssemblyDefinition();
            var client = caller.GetAssemblyDefinition();
            string name = caller.GetString(client.Name);
            // Recognize canonical, unescaped simple names only.
            if (name.Length == 0 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')))
                return false;
            string? keyed = client.PublicKey.IsNil ? null :
                name + ", PublicKey=" + Convert.ToHexString(caller.GetBlobBytes(client.PublicKey));
            foreach (var handle in owner.GetCustomAttributes())
            {
                charge?.Invoke(1);
                var attribute = md.GetCustomAttribute(handle);
                if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
                var ctor = md.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
                if (!md.StringComparer.Equals(ctor.Name, ".ctor") ||
                    !Platform(md, ctor.Parent, "InternalsVisibleToAttribute", "System.Runtime.CompilerServices") ||
                    md.GetBlobContent(ctor.Signature) is not [0x20, 1, 1, 0x0e]) continue;

                // ECMA-335 II.23.3: prolog, one SerString, zero named args.
                var blob = md.GetBlobReader(attribute.Value);
                charge?.Invoke(1 + blob.Length / 64);
                if (blob.ReadUInt16() != 1 || blob.ReadSerializedString() is not { } target ||
                    blob.RemainingBytes != 2 || blob.ReadUInt16() != 0) continue;
                if (owner.PublicKey.IsNil && client.PublicKey.IsNil && target == name) return true;
                if (keyed != null && target.StartsWith(name + ", PublicKey=", StringComparison.Ordinal) &&
                    string.Equals(target, keyed, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private string Import(MetadataReader caller, EntityHandle handle, string site, int depth = 0)
        {
            if (handle.Kind != HandleKind.TypeReference || handle.IsNil)
                throw new Unsupported($"{site}: expected a class reference");
            var definition = ResolveReference(caller, (TypeReferenceHandle)handle, site);
            if (depth > 0 && md.GetTypeDefinition(definition).Attributes.HasFlag(TypeAttributes.Sealed))
                throw new Unsupported($"{site}: sealed base type");
            return Class(definition, site, depth);
        }

        private TypeDefinitionHandle ResolveReference(MetadataReader caller, TypeReferenceHandle handle, string site)
        {
            var type = caller.GetTypeReference(handle);
            if (type.ResolutionScope.Kind != HandleKind.AssemblyReference)
                throw new Unsupported($"{site}: expected an assembly-scoped class");
            CheckReference(caller, (AssemblyReferenceHandle)type.ResolutionScope, site);
            string name = caller.GetString(type.Name);
            if (!type.Namespace.IsNil) name = caller.GetString(type.Namespace) + "." + name;
            var definition = imageOwner.FindHeapType(name, charge);
            if (definition.IsNil) throw new Unsupported($"{site}: missing implementation of {name}");
            var target = md.GetTypeDefinition(definition);
            var visibility = target.Attributes & TypeAttributes.VisibilityMask;
            if (visibility != TypeAttributes.Public && !(visibility == TypeAttributes.NotPublic && IsFriend(caller)))
                throw new Unsupported($"{site}: inaccessible or invalid base type {name}");
            return definition;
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
            return imports.BindImport(md, key, result, parameters, site, op);
        }

        private HeapInstruction BindImport(MetadataReader caller, string key, string result,
            string[] parameters, string site, ILOpCode op)
        {
            var definition = SelectHeap(md, key, token, charge);
            if (definition.IsNil) throw new Unsupported($"{site}: missing target {key}");
            var access = md.GetMethodDefinition(definition).Attributes & MethodAttributes.MemberAccessMask;
            if (access != MethodAttributes.Public && !(access == MethodAttributes.Assembly && IsFriend(caller)))
                throw new Unsupported($"{site}: inaccessible target {key}");
            var call = Call(definition, site, op);
            if (call.Type != result || !parameters.SequenceEqual(call.Parameters!))
                throw new Unsupported($"{site}: incompatible implementation signature {key}");
            return call with { Assembly = Identity };
        }
    }
}
