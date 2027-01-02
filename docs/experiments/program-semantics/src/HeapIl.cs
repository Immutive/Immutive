using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

internal sealed partial class IlModule
{
    internal HeapBody? ResolveHeap(string key, CancellationToken token, bool external = false,
        string? initializedType = null, Action<int>? charge = null, bool requireInitializer = false,
        HashSet<TypeInitialization>? prerequisites = null, IlModule? dependency = null, IlModule? primary = null,
        bool overrideEntry = false)
    {
        token.ThrowIfCancellationRequested();
        using var pe = new PEReader(image);
        var md = pe.GetMetadataReader();
        var selected = SelectHeap(md, key, token, charge, overrideEntry);
        if (selected.IsNil) return null;
        CheckImplementation(md, key);

        var type = md.GetTypeDefinition(md.GetMethodDefinition(selected).GetDeclaringType());
        if (requireInitializer && (initializedType != TypeName(md, type) || !HasInitializer(md, type)))
            throw new Unsupported($"{key}: expected a type initializer on the selected IL entry");
        using var other = dependency == null ? null : new PEReader(dependency.image);
        return Reader(md, pe, token, initializedType, charge, prerequisites, dependency, other, primary)
            .Read(selected, key, Version, external, overrideEntry);
    }

    // Bind one supplied runtime class. This proves its upward chain only.
    // It does not enumerate possible receiver types for virtual dispatch.
    internal HeapClass[] ResolveHeapReceiver(string typeName, CancellationToken token, Action<int> charge,
        IlModule? dependency, HashSet<TypeInitialization>? prerequisites)
    {
        token.ThrowIfCancellationRequested();
        using var pe = new PEReader(image);
        var md = pe.GetMetadataReader();
        CheckImplementation(md, typeName);

        int dot = typeName.LastIndexOf('.');
        string ns = dot < 0 ? "" : typeName[..dot], name = typeName[(dot + 1)..];
        TypeDefinitionHandle selected = default;
        int scanned = 0;
        foreach (var handle in md.TypeDefinitions)
        {
            if ((scanned++ & 63) == 0) charge(1);
            var type = md.GetTypeDefinition(handle);
            if (type.IsNested || !md.StringComparer.Equals(type.Name, name) ||
                !md.StringComparer.Equals(type.Namespace, ns)) continue;
            if (!selected.IsNil || type.Attributes.HasFlag(TypeAttributes.Abstract))
                throw new Unsupported($"Ambiguous or abstract heap receiver: {typeName}");
            selected = handle;
        }
        if (selected.IsNil || !HeapReader.ReceiverType(md, selected, typeName))
            throw new Unsupported($"Expected a concrete heap receiver: {typeName}");
        using var other = dependency == null ? null : new PEReader(dependency.image);
        return Reader(md, pe, token, null, charge, prerequisites, dependency, other, null).ReceiverChain(selected, typeName);
    }

    // Extra types supply evidence only, never a closed list of possible
    // runtime classes. Check the complete chain in the same pair of images.
    internal HeapClass[] ResolveHeapTypes(ImmutableArray<string> names, CancellationToken token,
        Action<int> charge, IlModule? dependency, string? initializedType, HashSet<TypeInitialization>? premises)
    {
        using var pe = new PEReader(image);
        var md = pe.GetMetadataReader();
        using var other = dependency == null ? null : new PEReader(dependency.image);
        var reader = Reader(md, pe, token, initializedType, charge, premises, dependency, other, null);
        foreach (string name in names)
        {
            charge(1);
            if (string.IsNullOrEmpty(name)) throw new Unsupported("Expected a runtime class name");
            var selected = FindHeapType(name, charge);
            if (selected.IsNil || md.GetTypeDefinition(selected).Attributes.HasFlag(TypeAttributes.Abstract) ||
                !HeapReader.ReceiverType(md, selected, name))
                throw new Unsupported($"Expected a concrete class in the primary implementation: {name}");
            reader.Class(selected, name);
        }
        return [.. reader.Schema()];
    }

    // The primary reader may import definitions. A dependency reader cannot
    // follow another image and must check for aliases with the primary schema.
    private sealed partial class HeapReader(IlModule imageOwner, MetadataReader md, PEReader pe, CancellationToken token,
        string? initializedType, Action<int>? charge, HashSet<TypeInitialization>? prerequisites = null,
        IlModule? primary = null, HeapReader? imports = null)
    {
        // A mixed caller must not give two declaring types the same storage name.
        private readonly Dictionary<TypeDefinitionHandle, HeapClass> classes = [];
        private readonly Dictionary<MethodDefinitionHandle, HeapInstruction> constructors = [];
        private const string BoolTemporary = "<bool temporary>";

        internal HeapBody Read(MethodDefinitionHandle handle, string key, string version, bool external, bool overrideEntry)
        {
            var method = md.GetMethodDefinition(handle);
            var (name, parameters, result, instance) = Signature(handle, key, overrideEntry: overrideEntry);
            key = HeapKey.Format(name, parameters, instance);
            // At this point classes contains just the owner and the classes
            // exposed by the signature. Internal implementation types may be private.
            // Mixed calls still require a direct Object base at the boundary.
            // A replacement image must not silently turn a method into a getter.
            if (external && (method.Attributes.HasFlag(MethodAttributes.SpecialName) ||
                classes.Values.Any(t => t.Parent != null || t.Abstract)))
                throw new Unsupported($"{key}: unsupported external getter or class hierarchy");
            if (external && ((method.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Public ||
                classes.Keys.Any(h => (md.GetTypeDefinition(h).Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public)))
                throw new Unsupported($"{key}: external target is not public");
            var body = pe.GetMethodBody(method.RelativeVirtualAddress);
            if (!body.ExceptionRegions.IsEmpty) throw new Unsupported($"{key}: exception handlers");
            string[] locals = [];
            if (!body.LocalSignature.IsNil)
            {
                var blob = md.GetBlobReader(md.GetStandaloneSignature(body.LocalSignature).Signature);
                if (!body.LocalVariablesInitialized || blob.ReadSignatureHeader().Kind != SignatureKind.LocalVariables)
                    throw new Unsupported($"{key}: expected initialized locals");
                locals = Slots(ref blob, blob.ReadCompressedInteger(), key, locals: true);
            }
            var code = Decode(body.GetILReader(), key, parameters, locals, instance);
            return new HeapBody(key, version, parameters, result, locals.Length, code,
                DeclaredTypes: [.. classes.Values.Select(t => t.Name)], DefinitionToken: MetadataTokens.GetToken(handle),
                Instance: instance, Classes: [.. Schema()]);
        }

        // Populated on demand and extended as each class is decoded.
        // A long sequence of different result types never rebuilds its
        // entire name index for each direct call or generic constraint.
        private Dictionary<string, HeapClass>? byName;

        private HeapClass? KnownClass(string name)
        {
            byName ??= LocalClasses().ToDictionary(t => t.Name, StringComparer.Ordinal);
            return byName.GetValueOrDefault(name) ?? imports?.KnownClass(name);
        }

        private IEnumerable<HeapClass> LocalClasses()
        {
            foreach (var (handle, type) in classes)
                if (!md.GetTypeDefinition(handle).Attributes.HasFlag(TypeAttributes.Abstract | TypeAttributes.Sealed))
                    yield return type;
        }

        internal IEnumerable<HeapClass> Schema()
        {
            foreach (var type in LocalClasses()) yield return type;
            if (imports != null)
                foreach (var type in imports.Schema()) yield return type;
        }

        internal static bool Platform(MetadataReader md, EntityHandle handle, string name, string ns = "System") =>
            MatchesPlatform(md, handle, name, ns, storageRoot: false);

        // These two roots are local to direct-entry storage witnesses.
        // Do not extend general heap binding or imports.
        internal static bool StorageRoot(MetadataReader md, EntityHandle handle) =>
            MatchesPlatform(md, handle, "Object", "System", storageRoot: true);

        internal static bool StorageValueType(MetadataReader md, EntityHandle handle) =>
            MatchesPlatform(md, handle, "ValueType", "System", storageRoot: true);

        private static bool MatchesPlatform(MetadataReader md, EntityHandle handle, string name, string ns, bool storageRoot)
        {
            if (handle.Kind != HandleKind.TypeReference) return false;
            var type = md.GetTypeReference((TypeReferenceHandle)handle);
            if (!md.StringComparer.Equals(type.Name, name) || !md.StringComparer.Equals(type.Namespace, ns) ||
                type.ResolutionScope.Kind != HandleKind.AssemblyReference) return false;
            var assembly = md.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope);
            if (!assembly.Culture.IsNil || (assembly.Flags &
                (AssemblyFlags.PublicKey | AssemblyFlags.ContentTypeMask | AssemblyFlags.Retargetable)) != 0) return false;
            var identity = (md.GetString(assembly.Name), Convert.ToHexStringLower(md.GetBlobBytes(assembly.PublicKeyOrToken)));
            if (storageRoot && identity == ("netstandard", "cc7b13ffcd2ddd51"))
                return assembly.Flags == 0 && assembly.Version == new Version(2, 0, 0, 0);
            // Only the CLI primitives already modeled here. This does not
            // import framework methods, grant friend access or unify runtimes.
            if (identity == ("mscorlib", "b77a5c561934e089"))
                return ns == "System" && (name is "Object" or "Enum" or "Int32" || storageRoot && name == "ValueType") &&
                    assembly.Flags == 0 && assembly.Version == new Version(4, 0, 0, 0);
            return identity is ("System.Private.CoreLib", "7cec85d7bea7798e") or ("System.Runtime", "b03f5f7f11d50a3a");
        }

        private bool ClassShape(TypeDefinition type, string name) =>
            !type.IsNested && type.GetGenericParameters().Count == 0 && !HeapKey.Reserved(name) &&
            (type.Attributes & (TypeAttributes.Interface | TypeAttributes.ExplicitLayout | TypeAttributes.Import)) == 0 &&
            !type.BaseType.IsNil && (type.BaseType.Kind == HandleKind.TypeDefinition ||
                Platform(md, type.BaseType, "Object") || imports != null && type.BaseType.Kind == HandleKind.TypeReference);

        internal static bool ReceiverType(MetadataReader md, TypeDefinitionHandle handle, string owner)
        {
            var type = md.GetTypeDefinition(handle);
            // An inherited class can still be identified. Its layout and
            // initialization prerequisites are checked separately by Class.
            if (HeapKey.Reserved(owner) || TypeName(md, type) != owner || type.Attributes.HasFlag(TypeAttributes.Interface) ||
                type.Attributes.HasFlag(TypeAttributes.Abstract | TypeAttributes.Sealed)) return false;
            if (type.BaseType.Kind != HandleKind.TypeReference) return true;
            var parent = md.GetTypeReference((TypeReferenceHandle)type.BaseType);
            return !md.StringComparer.Equals(parent.Namespace, "System") ||
                md.GetString(parent.Name) is not ("MulticastDelegate" or "Delegate" or "Enum" or "ValueType");
        }

        internal string Class(EntityHandle handle, string site, int depth = 0)
        {
            if (imports != null && handle.Kind == HandleKind.TypeReference)
                return imports.Import(md, handle, site);
            if (handle.IsNil || handle.Kind != HandleKind.TypeDefinition)
                throw new Unsupported($"{site}: expected a local class");
            var definition = (TypeDefinitionHandle)handle;
            if (depth == 0 && classes.TryGetValue(definition, out var known)) return known.Name;
            // Follow even previously seen parents to bound the entire chain.
            // This also rejects a cycle before returning any usable class.
            var current = definition;
            for (; ; depth++)
            {
                token.ThrowIfCancellationRequested();
                charge?.Invoke(1);
                if (depth >= 64) throw new Unsupported($"{site}: class hierarchy depth limit");
                var type = md.GetTypeDefinition(current);
                var parent = type.BaseType;
                string? importedBase = parent.Kind == HandleKind.TypeReference && !Platform(md, parent, "Object")
                    && imports != null ? imports.Import(md, parent, site, depth + 1) : null;
                if (!classes.ContainsKey(current))
                {
                    string name = TypeName(md, type);
                    if ((primary ?? imports?.Image) is { } opposite && !opposite.FindHeapType(name, charge).IsNil)
                        throw new Unsupported($"{site}: ambiguous type across implementation images: {name}");
                    if (!ClassShape(type, name))
                        throw new Unsupported($"{site}: unsupported class {name}");
                    charge?.Invoke(type.GetMethods().Count);
                    if (name != initializedType && HasInitializer(md, type))
                    {
                        if (prerequisites == null) throw new Unsupported($"{site}: type initializer on {name}");
                        prerequisites.Add(new(imageOwner.Identity, name, imageOwner.Version));
                    }
                    if (type.GetMethods().Any(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, "Finalize")))
                        throw new Unsupported($"{site}: finalizer on {name}");
                    string? baseName = parent.Kind == HandleKind.TypeDefinition ?
                        TypeName(md, md.GetTypeDefinition((TypeDefinitionHandle)parent)) : importedBase;
                    classes.Add(current, new(name, baseName, type.Attributes.HasFlag(TypeAttributes.Abstract) &&
                        !type.Attributes.HasFlag(TypeAttributes.Sealed), primary == null ? null : imageOwner.Version));
                    if (byName != null && !type.Attributes.HasFlag(TypeAttributes.Abstract | TypeAttributes.Sealed))
                        byName.Add(name, classes[current]);
                }
                if (parent.Kind != HandleKind.TypeDefinition) return classes[definition].Name;
                current = (TypeDefinitionHandle)parent;
            }
        }

        internal HeapClass[] ReceiverChain(TypeDefinitionHandle handle, string name)
        {
            Class(handle, name);
            return [classes[handle], .. Schema().Where(t => t.Name != name)];
        }

        // The enum TypeDef may be nested. The load observes its underlying
        // storage, never a boxed value or a static member of the enum.
        private string EnumStorage(EntityHandle handle, string site)
        {
            if (handle.IsNil || handle.Kind != HandleKind.TypeDefinition)
                throw new Unsupported($"{site}: expected a local enum");
            var type = md.GetTypeDefinition((TypeDefinitionHandle)handle);
            const TypeAttributes shape = TypeAttributes.Sealed | TypeAttributes.Abstract |
                TypeAttributes.Interface | TypeAttributes.ExplicitLayout | TypeAttributes.Import;
            if ((type.Attributes & shape) != TypeAttributes.Sealed ||
                !Platform(md, type.BaseType, "Enum") || type.GetGenericParameters().Count != 0 ||
                type.GetMethods().Count != 0)
                throw new Unsupported($"{site}: expected a non-generic enum");

            string? storage = null;
            foreach (var candidate in type.GetFields())
            {
                charge?.Invoke(1);
                var field = md.GetFieldDefinition(candidate);
                if (field.Attributes.HasFlag(FieldAttributes.Static | FieldAttributes.Literal)) continue;
                if (storage != null || field.Attributes != (FieldAttributes.Public |
                    FieldAttributes.SpecialName | FieldAttributes.RTSpecialName) ||
                    !md.StringComparer.Equals(field.Name, "value__"))
                    throw new Unsupported($"{site}: unsupported enum field");
                var signature = md.GetBlobReader(field.Signature);
                if (signature.ReadByte() != (byte)SignatureKind.Field || signature.RemainingBytes != 1)
                    throw new Unsupported($"{site}: unsupported enum storage");
                storage = (SignatureTypeCode)signature.ReadByte() switch
                {
                    SignatureTypeCode.SByte => "<i1>",
                    SignatureTypeCode.Byte => "<u1>",
                    SignatureTypeCode.Int16 => "<i2>",
                    SignatureTypeCode.UInt16 => "<u2>",
                    SignatureTypeCode.Int32 => "<i4>",
                    SignatureTypeCode.UInt32 => "<u4>",
                    _ => throw new Unsupported($"{site}: expected an enum with at most 32 bits")
                };
            }
            return storage ?? throw new Unsupported($"{site}: missing enum storage");
        }

        // Read the raw class tag: ReadSignatureTypeCode merges classes and value types.
        private string ValueType(ref BlobReader blob, string site, bool byRef = false, bool result = false,
            bool local = false, bool fieldRead = false)
        {
            var signature = blob;
            return blob.ReadByte() switch
            {
                (byte)SignatureTypeCode.Void when result => "void",
                (byte)SignatureTypeCode.Int32 => "int",
                (byte)SignatureTypeCode.String => "string",
                (byte)SignatureTypeCode.Double when result || fieldRead => "double",
                (byte)SignatureTypeCode.Boolean when local => BoolTemporary,
                (byte)SignatureTypeCode.Boolean when result || fieldRead => "<bool>",
                (byte)SignatureTypeKind.ValueType when fieldRead => EnumStorage(blob.ReadTypeHandle(), site),
                (byte)SignatureTypeKind.Class => Class(blob.ReadTypeHandle(), site),
                (byte)SignatureTypeCode.SZArray when blob.ReadSignatureTypeCode() == SignatureTypeCode.Int32 => "int[]",
                (byte)SignatureTypeCode.ByReference when byRef && blob.ReadSignatureTypeCode() == SignatureTypeCode.Int32 => "ref int",
                _ => throw UnsupportedSlot(signature, site)
            };
        }

        // Retain the first unsupported slot. For an enum or generic instance
        // the name describes the signature operand, not a successful binding.
        private Unsupported UnsupportedSlot(BlobReader signature, string site)
        {
            const byte value = (byte)SignatureTypeKind.ValueType, reference = (byte)SignatureTypeKind.Class;
            byte tag = signature.ReadByte();
            string reason = $"{site}: unsupported heap type ";
            if (tag == (byte)SignatureTypeCode.SZArray)
            {
                reason += "SZArray ";
                tag = signature.ReadByte();
            }
            reason += tag switch
            {
                value => "ValueType",
                reference => "Class",
                _ => ((SignatureTypeCode)tag).ToString()
            };
            if (tag == (byte)SignatureTypeCode.GenericTypeInstance) signature.ReadByte();
            else if (tag is not (value or reference)) return new(reason);
            var handle = signature.ReadTypeHandle();
            if (handle.Kind == HandleKind.TypeDefinition)
                return new($"{reason} {TypeName(md, md.GetTypeDefinition((TypeDefinitionHandle)handle))}");
            if (handle.Kind != HandleKind.TypeReference) return new(reason);
            var type = md.GetTypeReference((TypeReferenceHandle)handle);
            var name = type.Namespace.IsNil ? md.GetString(type.Name) :
                md.GetString(type.Namespace) + "." + md.GetString(type.Name);
            return new($"{reason} {name}");
        }

        private string[] Slots(ref BlobReader blob, int count, string site, bool locals = false)
        {
            if ((uint)count > blob.RemainingBytes) throw new Unsupported($"{site}: invalid signature size");
            var slots = new string[count];
            for (int i = 0; i < slots.Length; i++) slots[i] = ValueType(ref blob, site, byRef: true, local: locals);
            if (blob.RemainingBytes != 0) throw new Unsupported($"{site}: trailing signature data");
            return slots;
        }

        private (string Name, string[] Parameters, string Result, bool Instance) Signature(MethodDefinitionHandle handle, string site,
            HashSet<Dependency>? structural = null, bool sequence = false, bool overrideEntry = false)
        {
            var method = md.GetMethodDefinition(handle);
            string owner = Class(method.GetDeclaringType(), site);
            string name = md.GetString(method.Name);
            if (name.Contains('.')) throw new Unsupported($"{site}: unsupported method name");
            const MethodImplAttributes optimization = MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization |
                MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization;
            bool instance = !method.Attributes.HasFlag(MethodAttributes.Static);
            if (method.RelativeVirtualAddress == 0 || method.GetGenericParameters().Count != 0 ||
                method.Attributes.HasFlag(MethodAttributes.Virtual) != overrideEntry ||
                (method.Attributes & (MethodAttributes.Abstract | MethodAttributes.PinvokeImpl)) != 0 ||
                method.Attributes.HasFlag(MethodAttributes.SpecialName) && !IsGetter(md, handle, token, charge) ||
                (method.ImplAttributes & ~optimization) != 0 ||
                HasAttribute(md, method.GetCustomAttributes(), "UnmanagedCallersOnlyAttribute") ||
                HasAttribute(md, method.GetCustomAttributes(), "AsyncStateMachineAttribute"))
                throw new Unsupported(overrideEntry ? $"{site}: invalid override body" :
                    $"{site}: expected an ordinary nonvirtual managed method");

            var blob = md.GetBlobReader(method.Signature);
            if (blob.ReadSignatureHeader().RawValue != (instance ? 0x20 : 0) ||
                method.GetParameters().Any(p => (md.GetParameter(p).Attributes & (ParameterAttributes.In | ParameterAttributes.Out)) != 0))
                throw new Unsupported($"{site}: unsupported method signature");
            int count = blob.ReadCompressedInteger();
            string result = structural == null ? ValueType(ref blob, site, result: true) :
                CallResult(ref blob, site, structural, sequence);
            // HASTHIS is implicit in the signature but occupies IL argument 0.
            var parameters = Slots(ref blob, count, site);
            if (instance) parameters = [owner, .. parameters];
            return ($"{owner}.{name}", parameters, result, instance);
        }

        private HeapInstruction Call(EntityHandle handle, string site, ILOpCode op)
        {
            if (imports != null && handle.Kind == HandleKind.MemberReference && !handle.IsNil)
                return ImportedCall((MemberReferenceHandle)handle, site, op);
            if (handle.IsNil || handle.Kind != HandleKind.MethodDefinition)
                throw new Unsupported($"{site}: external or generic call");
            var (name, parameters, result, instance) = Signature((MethodDefinitionHandle)handle, site);
            // Roslyn also emits callvirt for nonvirtual methods to check the
            // receiver after the argument expressions have been evaluated.
            if (op == ILOpCode.Callvirt && !instance)
                throw new Unsupported($"{site}: callvirt requires an instance method");
            var dispatch = op == ILOpCode.Callvirt ? HeapDispatch.Checked :
                instance ? HeapDispatch.Direct : HeapDispatch.Static;
            return new(HeapOp.Call, site, Name: name, Type: result, Parameters: parameters,
                DefinitionToken: MetadataTokens.GetToken(handle), Dispatch: dispatch);
        }

        private HeapInstruction ClassTest(EntityHandle handle, string site, ILOpCode opcode)
        {
            // TypeDef is required even if the operand turns out to be null.
            // Class validates the entire chain and its initialization premises.
            if (handle.Kind != HandleKind.TypeDefinition)
                throw new Unsupported($"{site}: expected a local cast target");
            string target = Class(handle, site);
            var type = md.GetTypeDefinition((TypeDefinitionHandle)handle);
            if (type.Attributes.HasFlag(TypeAttributes.Abstract | TypeAttributes.Sealed))
                throw new Unsupported($"{site}: static cast target");
            return new(opcode == ILOpCode.Isinst ? HeapOp.IsInstance : HeapOp.CastClass, site, Type: target);
        }

        private HeapInstruction Field(EntityHandle handle, string site, HeapOp op)
        {
            if (handle.Kind != HandleKind.FieldDefinition) throw new Unsupported($"{site}: expected local field");
            var field = md.GetFieldDefinition((FieldDefinitionHandle)handle);
            string owner = Class(field.GetDeclaringType(), site);
            string name = md.GetString(field.Name);
            // A dot in a compiler-generated field name would obscure the
            // declaring type in the qualified field key.
            if (name.Contains('.')) throw new Unsupported($"{site}: unsupported field name");
            bool shared = op is HeapOp.Static or HeapOp.StaticAddress or HeapOp.StoreStatic;
            var blob = md.GetBlobReader(field.Signature);
            if (shared != field.Attributes.HasFlag(FieldAttributes.Static) ||
                (field.Attributes & (FieldAttributes.Literal | FieldAttributes.HasFieldRVA)) != 0 ||
                HasAttribute(md, field.GetCustomAttributes(), "ThreadStaticAttribute") ||
                HasAttribute(md, field.GetCustomAttributes(), "ContextStaticAttribute") ||
                blob.ReadSignatureHeader().Kind != SignatureKind.Field)
                throw new Unsupported($"{site}: unsupported field");
            string type = ValueType(ref blob, site, fieldRead: op is HeapOp.Field or HeapOp.Static);
            if (blob.RemainingBytes != 0 || (type != "int" && op is HeapOp.FieldAddress or HeapOp.StaticAddress))
                throw new Unsupported($"{site}: unsupported field signature or address");
            return new(op, site, Name: $"{owner}.{name}", Type: type);
        }

        // The only admitted body is Object::.ctor followed by zero or more
        // this.field = argument stores. Keep repeated writes in execution order.
        private HeapInstruction New(EntityHandle handle, string site)
        {
            if (handle.Kind != HandleKind.MethodDefinition) throw new Unsupported($"{site}: external constructor");
            var definition = (MethodDefinitionHandle)handle;
            if (constructors.TryGetValue(definition, out var known)) return known with { Site = site };
            var ctor = md.GetMethodDefinition(definition);
            string name = Class(ctor.GetDeclaringType(), site);
            var signature = md.GetBlobReader(ctor.Signature);
            if (classes[ctor.GetDeclaringType()] is not { Parent: null, Abstract: false } ||
                ctor.RelativeVirtualAddress == 0 || ctor.ImplAttributes != MethodImplAttributes.IL ||
                (ctor.Attributes & (MethodAttributes.Static | MethodAttributes.Virtual | MethodAttributes.PinvokeImpl)) != 0 ||
                !md.StringComparer.Equals(ctor.Name, ".ctor") || signature.ReadSignatureHeader().RawValue != 0x20 ||
                ctor.GetParameters().Any(p => (md.GetParameter(p).Attributes & (ParameterAttributes.In | ParameterAttributes.Out)) != 0))
                throw new Unsupported($"{site}: unsupported constructor");
            int count = signature.ReadCompressedInteger();
            if (signature.ReadSignatureTypeCode() != SignatureTypeCode.Void)
                throw new Unsupported($"{site}: expected a void constructor");
            var parameters = Slots(ref signature, count, site);
            if (parameters.Contains("ref int"))
                throw new Unsupported($"{site}: reference parameter in constructor");

            var body = pe.GetMethodBody(ctor.RelativeVirtualAddress);
            var il = body.GetILReader();
            ILOpCode Next()
            {
                int op;
                do
                {
                    token.ThrowIfCancellationRequested();
                    op = il.ReadByte();
                } while (op == (int)ILOpCode.Nop);
                return (ILOpCode)(op == 0xfe ? 0xfe00 | il.ReadByte() : op);
            }

            if (!body.ExceptionRegions.IsEmpty || Next() != ILOpCode.Ldarg_0 || Next() != ILOpCode.Call ||
                MetadataTokens.EntityHandle(il.ReadInt32()) is not { Kind: HandleKind.MemberReference } target)
                throw new Unsupported($"{site}: unsupported constructor");
            var method = md.GetMemberReference((MemberReferenceHandle)target);
            ReadOnlySpan<byte> empty = [0x20, 0, 1]; // instance void ()
            if (!Platform(md, method.Parent, "Object") || !md.StringComparer.Equals(method.Name, ".ctor") ||
                !md.GetBlobBytes(method.Signature).AsSpan().SequenceEqual(empty))
                throw new Unsupported($"{site}: expected System.Object constructor");

            var stores = new List<HeapInitialization>();
            ILOpCode op;
            while ((op = Next()) == ILOpCode.Ldarg_0)
            {
                var load = Next();
                int argument = load switch
                {
                    >= ILOpCode.Ldarg_1 and <= ILOpCode.Ldarg_3 => load - ILOpCode.Ldarg_1,
                    ILOpCode.Ldarg_s => il.ReadByte() - 1,
                    ILOpCode.Ldarg => il.ReadUInt16() - 1,
                    _ => -1
                };
                if ((uint)argument >= count || Next() != ILOpCode.Stfld)
                    throw new Unsupported($"{site}: unsupported constructor");
                string storeSite = $"{name}..ctor [{MetadataTokens.GetToken(definition):X8}] IL_{il.Offset - 1:x4}";
                var field = MetadataTokens.EntityHandle(il.ReadInt32());
                if (field.Kind != HandleKind.FieldDefinition ||
                    md.GetFieldDefinition((FieldDefinitionHandle)field).GetDeclaringType() != ctor.GetDeclaringType())
                    throw new Unsupported($"{storeSite}: expected a field on this class");
                var store = Field(field, storeSite, HeapOp.StoreField);
                if (store.Type != parameters[argument]) throw new Unsupported($"{storeSite}: constructor type mismatch");
                stores.Add(new(argument, store.Name![(name.Length + 1)..], parameters[argument], storeSite));
            }
            if (op != ILOpCode.Ret || il.RemainingBytes != 0)
                throw new Unsupported($"{site}: unsupported constructor");
            return constructors[definition] = new(HeapOp.NewObject, site, Type: name,
                Parameters: parameters, Initializations: [.. stores]);
        }

        private HeapInstruction[] Decode(BlobReader il, string key, string[] arguments, string[] locals, bool instance)
        {
            var code = new List<HeapInstruction>();
            var offsets = new Dictionary<int, int>();
            while (il.RemainingBytes > 0)
            {
                token.ThrowIfCancellationRequested();
                offsets.Add(il.Offset, code.Count);
                string site = $"{key} IL_{il.Offset:x4}";
                int value = il.ReadByte();
                if (value == 0xfe) value = 0xfe00 | il.ReadByte();
                var op = (ILOpCode)value;
                if (op == ILOpCode.Switch)
                {
                    // ECMA-335 III, switch. All signed deltas share the same
                    // origin, the instruction immediately after the table.
                    int count = il.ReadInt32();
                    if ((uint)count > il.RemainingBytes / 4) throw new Unsupported($"{site}: invalid switch size");
                    charge?.Invoke(count);
                    int end = checked(il.Offset + 4 * count);
                    var targets = new int[count];
                    for (int i = 0; i < count; i++) targets[i] = checked(end + il.ReadInt32());
                    code.Add(new(HeapOp.Switch, site, Targets: targets));
                    continue;
                }
                if (op.IsBranch())
                {
                    int delta = op.GetBranchOperandSize() == 1 ? il.ReadSByte() : il.ReadInt32();
                    var branch = op.GetLongBranch();
                    HeapOp? comparison = branch switch
                    {
                        ILOpCode.Beq or ILOpCode.Bne_un => HeapOp.Equal,
                        ILOpCode.Blt or ILOpCode.Bge => HeapOp.Less,
                        ILOpCode.Bgt or ILOpCode.Ble => HeapOp.Greater,
                        _ => null
                    };
                    if (comparison.HasValue) code.Add(new(comparison.Value, site));
                    var jump = branch switch
                    {
                        ILOpCode.Br => HeapOp.Branch,
                        ILOpCode.Brtrue or ILOpCode.Beq or ILOpCode.Blt or ILOpCode.Bgt => HeapOp.BranchTrue,
                        ILOpCode.Brfalse or ILOpCode.Bne_un or ILOpCode.Bge or ILOpCode.Ble => HeapOp.BranchFalse,
                        _ => throw new Unsupported($"{site}: unsupported IL branch {op}")
                    };
                    code.Add(new(jump, site, checked(il.Offset + delta)));
                    continue;
                }
                HeapInstruction step = op switch
                {
                    ILOpCode.Nop => new(HeapOp.Nop, site),
                    ILOpCode.Ldnull => new(HeapOp.Null, site),
                    ILOpCode.Castclass or ILOpCode.Isinst =>
                        ClassTest(MetadataTokens.EntityHandle(il.ReadInt32()), site, op),
                    ILOpCode.Ldc_i4_m1 => new(HeapOp.Constant, site, -1),
                    >= ILOpCode.Ldc_i4_0 and <= ILOpCode.Ldc_i4_8 => new(HeapOp.Constant, site, op - ILOpCode.Ldc_i4_0),
                    ILOpCode.Ldc_i4_s => new(HeapOp.Constant, site, il.ReadSByte()),
                    ILOpCode.Ldc_i4 => new(HeapOp.Constant, site, il.ReadInt32()),
                    >= ILOpCode.Ldarg_0 and <= ILOpCode.Ldarg_3 => new(HeapOp.Argument, site, op - ILOpCode.Ldarg_0),
                    ILOpCode.Ldarg_s => new(HeapOp.Argument, site, il.ReadByte()),
                    ILOpCode.Ldarg => new(HeapOp.Argument, site, il.ReadUInt16()),
                    ILOpCode.Ldarga_s => new(HeapOp.ArgumentAddress, site, il.ReadByte()),
                    ILOpCode.Ldarga => new(HeapOp.ArgumentAddress, site, il.ReadUInt16()),
                    ILOpCode.Starg_s => new(HeapOp.StoreArgument, site, il.ReadByte()),
                    ILOpCode.Starg => new(HeapOp.StoreArgument, site, il.ReadUInt16()),
                    >= ILOpCode.Ldloc_0 and <= ILOpCode.Ldloc_3 => new(HeapOp.Local, site, op - ILOpCode.Ldloc_0),
                    ILOpCode.Ldloc_s => new(HeapOp.Local, site, il.ReadByte()),
                    ILOpCode.Ldloc => new(HeapOp.Local, site, il.ReadUInt16()),
                    ILOpCode.Ldloca_s => new(HeapOp.LocalAddress, site, il.ReadByte()),
                    ILOpCode.Ldloca => new(HeapOp.LocalAddress, site, il.ReadUInt16()),
                    >= ILOpCode.Stloc_0 and <= ILOpCode.Stloc_3 => new(HeapOp.StoreLocal, site, op - ILOpCode.Stloc_0),
                    ILOpCode.Stloc_s => new(HeapOp.StoreLocal, site, il.ReadByte()),
                    ILOpCode.Stloc => new(HeapOp.StoreLocal, site, il.ReadUInt16()),
                    ILOpCode.Dup => new(HeapOp.Dup, site),
                    ILOpCode.Pop => new(HeapOp.Pop, site),
                    ILOpCode.Add => new(HeapOp.Add, site),
                    ILOpCode.Add_ovf => new(HeapOp.AddChecked, site),
                    ILOpCode.Sub => new(HeapOp.Sub, site),
                    ILOpCode.Sub_ovf => new(HeapOp.SubChecked, site),
                    ILOpCode.Shr => new(HeapOp.Shr, site),
                    ILOpCode.Not => new(HeapOp.Not, site),
                    ILOpCode.And => new(HeapOp.And, site),
                    ILOpCode.Or => new(HeapOp.Or, site),
                    ILOpCode.Xor => new(HeapOp.Xor, site),
                    ILOpCode.Ldind_i4 => new(HeapOp.Read, site),
                    ILOpCode.Stind_i4 => new(HeapOp.Write, site),
                    ILOpCode.Ldfld => Field(MetadataTokens.EntityHandle(il.ReadInt32()), site, HeapOp.Field),
                    ILOpCode.Ldflda => Field(MetadataTokens.EntityHandle(il.ReadInt32()), site, HeapOp.FieldAddress),
                    ILOpCode.Stfld => Field(MetadataTokens.EntityHandle(il.ReadInt32()), site, HeapOp.StoreField),
                    ILOpCode.Ldsfld => Field(MetadataTokens.EntityHandle(il.ReadInt32()), site, HeapOp.Static),
                    ILOpCode.Ldsflda => Field(MetadataTokens.EntityHandle(il.ReadInt32()), site, HeapOp.StaticAddress),
                    ILOpCode.Stsfld => Field(MetadataTokens.EntityHandle(il.ReadInt32()), site, HeapOp.StoreStatic),
                    ILOpCode.Ldelem_i4 => new(HeapOp.Element, site),
                    ILOpCode.Stelem_i4 => new(HeapOp.StoreElement, site),
                    ILOpCode.Ldelema when Platform(md, MetadataTokens.EntityHandle(il.ReadInt32()), "Int32") =>
                        new(HeapOp.ElementAddress, site),
                    ILOpCode.Newarr when Platform(md, MetadataTokens.EntityHandle(il.ReadInt32()), "Int32") =>
                        new(HeapOp.NewArray, site),
                    ILOpCode.Ldlen when il.ReadByte() == (byte)ILOpCode.Conv_i4 => new(HeapOp.Length, site),
                    ILOpCode.Newobj => New(MetadataTokens.EntityHandle(il.ReadInt32()), site),
                    ILOpCode.Call or ILOpCode.Callvirt => Call(MetadataTokens.EntityHandle(il.ReadInt32()), site, op),
                    ILOpCode.Ceq => new(HeapOp.Equal, site),
                    ILOpCode.Clt => new(HeapOp.Less, site),
                    ILOpCode.Cgt => new(HeapOp.Greater, site),
                    ILOpCode.Cgt_un => new(HeapOp.GreaterUnsigned, site),
                    ILOpCode.Ret => new(HeapOp.Return, site),
                    _ => throw new Unsupported($"{site}: unsupported IL opcode {op}")
                };
                string[]? slots = step.Op switch
                {
                    HeapOp.Argument or HeapOp.StoreArgument or HeapOp.ArgumentAddress => arguments,
                    HeapOp.Local or HeapOp.StoreLocal or HeapOp.LocalAddress => locals,
                    _ => null
                };
                if (slots != null && (step.Index >= slots.Length ||
                    step.Op is HeapOp.LocalAddress or HeapOp.ArgumentAddress && slots[step.Index] != "int" ||
                    step.Op == HeapOp.StoreArgument && (slots[step.Index] == "ref int" || instance && step.Index == 0)))
                    throw new Unsupported($"{site}: invalid slot or unsupported reference");
                // Debug spills must preserve canonical 0/1. As before, reject
                // branches directly to the store which could bypass the producer.
                if (BoolStore(step) && (code.Count == 0 ||
                    code[^1].Op is not (HeapOp.Equal or HeapOp.Less or HeapOp.Greater or HeapOp.GreaterUnsigned) &&
                    code[^1] is not { Op: HeapOp.Field or HeapOp.Static or HeapOp.Call, Type: "<bool>" }))
                    throw new Unsupported($"{site}: expected a Boolean producer before a bool store");
                code.Add(step);
            }

            // Resolve after expanding compare-and-branch instructions. Verified IL
            // supplies compatible stacks at every target, including back edges.
            // Execution keeps the actual stack and charges each iteration.
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i] is { Op: HeapOp.Switch, Targets: { } table } dispatch)
                {
                    for (int j = 0; j < table.Length; j++)
                    {
                        if (!offsets.TryGetValue(table[j], out int destination) || BoolStore(code[destination]))
                            throw new Unsupported($"{dispatch.Site}: invalid switch target");
                        table[j] = destination;
                    }
                    continue;
                }
                if (code[i] is not { Op: HeapOp.Branch or HeapOp.BranchTrue or HeapOp.BranchFalse } branch) continue;
                if (!offsets.TryGetValue(branch.Index, out int target) || BoolStore(code[target]))
                    throw new Unsupported($"{branch.Site}: invalid branch target");
                code[i] = branch with { Index = target };
            }
            return code.ToArray();

            bool BoolStore(HeapInstruction step) => step.Op == HeapOp.StoreLocal && locals[step.Index] == BoolTemporary;
        }
    }
}
