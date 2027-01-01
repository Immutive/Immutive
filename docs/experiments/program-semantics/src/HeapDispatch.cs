using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>Structural evidence about the first call on a non-null receiver.
/// Neither the target's effects nor the continuation have been analyzed.</summary>
public sealed class HeapCallSite
{
    public string Method { get; }
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public long Work { get; }
    public string? ReceiverType { get; }
    public int? CallOffset { get; }
    public int? ContinuationOffset { get; }
    /// <summary>Number of earlier copies of this retained below the call.</summary>
    public int? RetainedReceivers { get; }
    public string? Declaration { get; }
    public int? DeclarationToken { get; }
    public string? Target { get; }
    public int? ImplementationToken { get; }
    public string? ResultType { get; }
    public ImmutableArray<Dependency> Dependencies { get; } = [];

    internal HeapCallSite(string method, string reason, long work) =>
        (Method, Reason, Work) = (method, reason, work);

    internal HeapCallSite(string method, string receiver, int offset, int retained, string declaration,
        MethodDefinitionHandle slot, string target, MethodDefinitionHandle body, string result,
        ImmutableArray<Dependency> dependencies, long work)
    {
        Method = method;
        ReceiverType = receiver;
        CallOffset = offset;
        ContinuationOffset = offset + 5;
        RetainedReceivers = retained;
        Declaration = declaration;
        DeclarationToken = MetadataTokens.GetToken(slot);
        Target = target;
        ImplementationToken = MetadataTokens.GetToken(body);
        ResultType = result;
        Dependencies = dependencies;
        Work = work;
    }
}

public sealed partial class AnalysisSession
{
    /// <summary>Bind a parameterless virtual call preceded only by nops and loads
    /// of this in a nonvirtual instance entry on a sealed class. IL only.</summary>
    public HeapCallSite BindFirstVirtualCall(string method, CancellationToken cancellationToken = default)
        => FirstCall(method, cancellationToken, false, out _);

    /// <summary>Compose a read, an optional guarded byref helper and an optional
    /// single-reference value constructor up to the first call's normal return.</summary>
    public HeapCallSummary AnalyzeFirstCall(string method, CancellationToken cancellationToken = default)
    {
        var site = FirstCall(method, cancellationToken, true, out var summary);
        return summary ?? new(site, site.Reason!, site.Work);
    }

    private IlModule CallImage()
    {
        if (source != null || module == null || heapDependencyError != null || heapDependency?.Identity == module.Identity)
            throw new Unsupported(moduleError ?? heapDependencyError ?? "Expected distinct IL implementation images");
        return module;
    }

    private HeapCallSite FirstCall(string method, CancellationToken cancellationToken,
        bool analyze, out HeapCallSummary? summary)
    {
        summary = null;
        ArgumentNullException.ThrowIfNull(method);
        var budget = new AnalysisBudget(options, cancellationToken);
        try
        {
            budget.Charge();
            return CallImage().FirstVirtualCall(method, heapDependency, budget, cancellationToken, analyze, out summary);
        }
        catch (Exception e) when (e is Unsupported or BadImageFormatException or OverflowException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(method, e.Message, budget.Work);
        }
    }
}

internal sealed partial class IlModule
{
    internal HeapCallSite FirstVirtualCall(string key, IlModule? dependency, AnalysisBudget budget,
        CancellationToken token, bool analyze, out HeapCallSummary? summary)
    {
        using var pe = new PEReader(image);
        var md = pe.GetMetadataReader();
        var entry = SelectHeap(md, key, token, budget.Charge);
        if (entry.IsNil) throw new Unsupported($"Missing implementation: {key}");
        CheckImplementation(md, key);
        using var other = dependency == null ? null : new PEReader(dependency.image);
        var reader = Reader(md, pe, token, null, budget.Charge, null, dependency, other, null);
        var site = reader.FirstCall(entry, key, budget);
        summary = null;
        if (analyze)
        {
            try { summary = reader.Compose(site, budget); }
            catch (Exception e) when (e is Unsupported or BadImageFormatException or OverflowException)
            {
                token.ThrowIfCancellationRequested();
                summary = new(site, e.Message, budget.Work);
            }
        }
        return site;
    }

    private sealed partial class HeapReader
    {
        private (TypeDefinitionHandle Receiver, MethodBodyBlock Body) CallEntry(MethodDefinitionHandle entry)
        {
            var method = md.GetMethodDefinition(entry);
            var receiver = method.GetDeclaringType();
            var type = md.GetTypeDefinition(receiver);
            if (!type.Attributes.HasFlag(TypeAttributes.Sealed) || type.Attributes.HasFlag(TypeAttributes.Abstract) ||
                method.Attributes.HasFlag(MethodAttributes.Static) || method.RelativeVirtualAddress == 0)
                throw new Unsupported("Expected a sealed instance receiver");

            var body = pe.GetMethodBody(method.RelativeVirtualAddress);
            if (!body.ExceptionRegions.IsEmpty) throw new Unsupported("Entry has exception handlers");
            return (receiver, body);
        }

        internal HeapCallSite FirstCall(MethodDefinitionHandle entry, string key, AnalysisBudget budget)
        {
            var (receiver, body) = CallEntry(entry);
            // No branch into a later instruction can change the first visit.
            var il = body.GetILReader();
            int copies = 0;
            while (il.RemainingBytes > 0)
            {
                budget.Charge();
                var op = (ILOpCode)il.ReadByte();
                if (op == ILOpCode.Nop) continue;
                if (op == ILOpCode.Ldarg_0) { copies++; continue; }
                if (op == ILOpCode.Callvirt && copies != 0 && il.RemainingBytes >= 4) break;
                throw new Unsupported("Expected an initial callvirt on this");
            }
            if (il.RemainingBytes < 4) throw new Unsupported("Missing virtual call");
            int offset = il.Offset - 1;
            var operand = MetadataTokens.EntityHandle(il.ReadInt32());
            if (operand.Kind != HandleKind.MethodDefinition || operand.IsNil)
                throw new Unsupported("Expected a local virtual declaration");
            var slot = (MethodDefinitionHandle)operand;
            var dependencies = new HashSet<Dependency>();
            var (name, args, _, instance) = Signature(entry, key, dependencies);
            key = HeapKey.Format(name, args, instance);
            var target = Dispatch(receiver, slot, key);
            dependencies.Add(new(key, imageOwner.Version, EvidenceKind.IL));
            string declaration = CallReference(slot, dependencies);
            string implementation = CallReference(target, dependencies);
            string result = VirtualResult(slot, key, dependencies);
            foreach (var item in Schema())
                if (item.ImportedVersion != null)
                    dependencies.Add(new(item.Name, item.ImportedVersion, EvidenceKind.ImplementationType));
            budget.Charge(dependencies.Count);
            return new(key, args[0], offset, copies - 1, declaration, slot, implementation,
                target, result, [.. dependencies], budget.Work);
        }

        private string CallReference(MethodDefinitionHandle handle, HashSet<Dependency> dependencies)
        {
            var m = md.GetMethodDefinition(handle);
            string owner = TypeName(md, md.GetTypeDefinition(m.GetDeclaringType()));
            string symbol = HeapKey.Format(owner + "." + md.GetString(m.Name), [owner], instance: true);
            dependencies.Add(new(symbol, imageOwner.Version, EvidenceKind.IL));
            return symbol;
        }

        // The selected slot starts at a local declaration. Ascend the actual
        // class chain, then follow reuse of that slot towards the receiver.
        // Reject competing declarations rather than guessing a dispatch rule.
        private MethodDefinitionHandle Dispatch(TypeDefinitionHandle receiver, MethodDefinitionHandle slot, string key)
        {
            var declaration = md.GetMethodDefinition(slot);
            string name = md.GetString(declaration.Name);
            if (name.Contains('.')) throw new Unsupported("Unsupported virtual method name");
            var signature = md.GetBlobContent(declaration.Signature);
            if (signature is not [0x20, 0, ..])
                throw new Unsupported("Expected a parameterless instance declaration");
            var path = new Stack<TypeDefinitionHandle>();
            for (var here = receiver; ; )
            {
                charge?.Invoke(1);
                path.Push(here);
                if (here == declaration.GetDeclaringType()) break;
                var parent = md.GetTypeDefinition(here).BaseType;
                if (parent.IsNil || parent.Kind != HandleKind.TypeDefinition || path.Count >= 64)
                    throw new Unsupported("Slot not on the local receiver chain");
                here = (TypeDefinitionHandle)parent;
            }

            MethodDefinitionHandle target = default;
            bool final = false;
            while (path.TryPop(out var owner))
            {
                var type = md.GetTypeDefinition(owner);
                if (type.GetMethodImplementations().Count != 0)
                    throw new Unsupported("Explicit method implementation on the slot path");
                bool seen = false;
                foreach (var candidate in type.GetMethods())
                {
                    charge?.Invoke(1);
                    var m = md.GetMethodDefinition(candidate);
                    if (!md.StringComparer.Equals(m.Name, name)) continue;
                    var flags = m.Attributes;
                    if (seen || final || target.IsNil && candidate != slot ||
                        (flags & (MethodAttributes.MemberAccessMask | MethodAttributes.Static |
                            MethodAttributes.Virtual | MethodAttributes.PinvokeImpl)) !=
                            (MethodAttributes.Public | MethodAttributes.Virtual) ||
                        flags.HasFlag(MethodAttributes.NewSlot) != target.IsNil ||
                        !md.GetBlobContent(m.Signature).AsSpan().SequenceEqual(signature.AsSpan()) ||
                        m.GetGenericParameters().Count != 0 ||
                        flags.HasFlag(MethodAttributes.SpecialName) && !IsGetter(md, candidate, token, charge))
                        throw new Unsupported($"{key}: ambiguous, hidden or unsupported virtual slot");
                    seen = true;
                    target = candidate;
                    final = flags.HasFlag(MethodAttributes.Final);
                }
            }
            var selected = md.GetMethodDefinition(target);
            const MethodImplAttributes optimization = MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization |
                MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization;
            if (selected.Attributes.HasFlag(MethodAttributes.Abstract) || selected.RelativeVirtualAddress == 0 ||
                (selected.ImplAttributes & ~optimization) != 0 ||
                HasAttribute(md, selected.GetCustomAttributes(), "UnmanagedCallersOnlyAttribute"))
                throw new Unsupported("Expected a concrete managed implementation");
            return target;
        }

        private string VirtualResult(MethodDefinitionHandle slot, string key, HashSet<Dependency> dependencies,
            bool sequence = false)
        {
            var blob = md.GetBlobReader(md.GetMethodDefinition(slot).Signature);
            blob.ReadUInt16(); // HASTHIS, zero arguments, checked by Dispatch.
            string result = CallResult(ref blob, key, dependencies, sequence);
            if (blob.RemainingBytes != 0) throw new Unsupported("Trailing return signature");
            return result;
        }

        private string CallResult(ref BlobReader blob, string key, HashSet<Dependency> dependencies,
            bool sequence = false)
        {
            string result;
            var copy = blob;
            byte kind = copy.ReadByte();
            if (sequence && kind == (byte)SignatureTypeKind.ValueType)
            {
                result = OpaqueValue(copy.ReadTypeHandle(), dependencies);
                blob = copy;
            }
            else if (kind == (byte)SignatureTypeCode.GenericTypeInstance)
            {
                if (copy.ReadByte() != (byte)SignatureTypeKind.ValueType)
                    throw new Unsupported("Expected an instantiated value type");
                var definition = copy.ReadTypeHandle();
                if (copy.ReadCompressedInteger() != 1 || copy.ReadByte() != (byte)SignatureTypeKind.Class)
                    throw new Unsupported("Expected one class argument");
                string argument = Class(copy.ReadTypeHandle(), key);
                result = ValueInstance(definition, argument, key, dependencies);
                blob = copy;
            }
            else
            {
                result = ValueType(ref blob, key, result: true);
                if (result == "<bool>") result = "bool";
            }
            return result;
        }

        private string ValueInstance(EntityHandle definition, string argument, string key, HashSet<Dependency> dependencies)
        {
            var owner = this;
            TypeDefinitionHandle type;
            if (definition.Kind == HandleKind.TypeDefinition)
                type = (TypeDefinitionHandle)definition;
            else if (definition.Kind == HandleKind.TypeReference && imports != null)
            {
                owner = imports;
                type = owner.ResolveReference(md, (TypeReferenceHandle)definition, key);
            }
            else throw new Unsupported("Missing implementation of the generic value type");

            string name = owner.GenericValue(type, argument, this);
            var opposite = owner == this ? imports?.Image : imageOwner;
            if (opposite != null && !opposite.FindHeapType(name, charge).IsNil)
                throw new Unsupported($"Ambiguous generic value type {name}");
            dependencies.Add(new(name, owner.Image.Version, EvidenceKind.ImplementationType));
            return $"{name}[{argument}]";
        }

        private string ValueDefinition(TypeDefinitionHandle type, int arity)
        {
            var t = md.GetTypeDefinition(type);
            charge?.Invoke(t.GetMethods().Count + 1);
            string name = TypeName(md, t);
            if (t.IsNested || HeapKey.Reserved(name) || !t.Attributes.HasFlag(TypeAttributes.Public) ||
                !t.Attributes.HasFlag(TypeAttributes.Sealed) ||
                (t.Attributes & (TypeAttributes.ExplicitLayout | TypeAttributes.Abstract |
                    TypeAttributes.Interface | TypeAttributes.Import)) != 0 ||
                !Platform(md, t.BaseType, "ValueType") || t.GetGenericParameters().Count != arity ||
                HasAttribute(md, t.GetCustomAttributes(), "IsByRefLikeAttribute"))
                throw new Unsupported("Unsupported value type");
            if (HasInitializer(md, t))
            {
                // An open definition alone would not identify a closed initialization.
                if (prerequisites == null || arity != 0) throw new Unsupported("Type initializer on " + name);
                prerequisites.Add(new(imageOwner.Identity, name, imageOwner.Version));
            }
            return name;
        }

        private string GenericValue(TypeDefinitionHandle type, string argument, HeapReader caller)
        {
            string name = ValueDefinition(type, 1);
            if (caller.KnownClass(argument) is not { } argumentType) throw new Unsupported("Unsupported type argument");
            var t = md.GetTypeDefinition(type);
            var parameter = md.GetGenericParameter(t.GetGenericParameters().Single());
            if ((parameter.Attributes & ~GenericParameterAttributes.ReferenceTypeConstraint) != 0)
                throw new Unsupported("Unsupported generic parameter constraint");
            foreach (var handle in parameter.GetConstraints())
            {
                charge?.Invoke(1);
                var bound = md.GetGenericParameterConstraint(handle).Type;
                if (bound.Kind != HandleKind.TypeDefinition)
                    throw new Unsupported("Unresolved generic constraint");
                string required = Class(bound, argument);
                var current = argumentType;
                while (current.Name != required)
                {
                    charge?.Invoke(1);
                    if (current.Parent == null || (current = caller.KnownClass(current.Parent)) == null)
                        throw new Unsupported($"Unverified type constraint {required}");
                }
            }
            return name;
        }
    }
}
