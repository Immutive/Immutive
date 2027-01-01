using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>One position on the IL evaluation stack. Exactly one source
/// identifies an entry argument or an earlier call, numbered from zero.
/// Type is the declared signature type. A byref origin identifies the
/// address only. Aliasing can change the contents during a call.</summary>
public sealed class HeapStackValue
{
    public string Type { get; }
    public int? Argument { get; }
    public int? CallIndex { get; }
    internal HeapStackValue(string type, int? argument, int? call) =>
        (Type, Argument, CallIndex) = (type, argument, call);
}

/// <summary>One local call on this. IsCallVirt describes the IL opcode.</summary>
public sealed record HeapBoundCall(int CallOffset, int ContinuationOffset, bool IsCallVirt,
    string Declaration, int DeclarationToken, string Target, int ImplementationToken, string ResultType);

/// <summary>First traversal from entry with a non-null receiver, conditional
/// on normal return of earlier calls. Callee bodies and their additional type
/// initializations are outside this query. No guarantee of reachability,
/// termination, effects or return values.</summary>
public sealed class HeapCallSequence
{
    public string Method { get; }
    public string? Reason { get; }
    public bool Complete => Reason == null;
    public long Work { get; }
    public ImmutableArray<HeapBoundCall> Calls { get; } = [];
    /// <summary>Bottom to top on normal return of the requested calls.</summary>
    public ImmutableArray<HeapStackValue> Stack { get; } = [];
    public ImmutableArray<Dependency> Dependencies { get; } = [];
    public ImmutableArray<TypeInitialization> RequiredInitializations { get; } = [];

    internal HeapCallSequence(string key, string reason, long work) =>
        (Method, Reason, Work) = (key, reason, work);

    internal HeapCallSequence(string key, ImmutableArray<HeapBoundCall> calls, ImmutableArray<HeapStackValue> stack,
        ImmutableArray<Dependency> dependencies, ImmutableArray<TypeInitialization> required, long work) =>
        (Method, Calls, Stack, Dependencies, RequiredInitializations, Work) =
        (key, calls, stack, dependencies, required, work);
}

public sealed partial class AnalysisSession
{
    /// <summary>Trace exactly count parameterless local calls on this at
    /// the start of a sealed instance entry. Permit only argument loads
    /// and nops between calls. Inspect no instruction after the last call.</summary>
    public HeapCallSequence BindCallSequence(string method, int count, CancellationToken cancellationToken = default) =>
        BindSequence(method, count, false, cancellationToken);

    /// <summary>Collect assumptions of successful prior initialization for
    /// the types used by this structural query. No initializer is executed.</summary>
    public HeapCallSequence BindCallSequenceAssumingInitializedTypes(string method, int count,
        CancellationToken cancellationToken = default) => BindSequence(method, count, true, cancellationToken);

    private HeapCallSequence BindSequence(string method, int count, bool collect, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var budget = new AnalysisBudget(options, token);
        try
        {
            budget.Charge();
            return CallImage().CallSequence(method, count, heapDependency, collect, budget, token);
        }
        catch (Exception e) when (e is Unsupported or BadImageFormatException or OverflowException)
        {
            token.ThrowIfCancellationRequested();
            return new(method, e.Message, budget.Work);
        }
    }
}

internal sealed partial class IlModule
{
    internal HeapCallSequence CallSequence(string key, int count, IlModule? dependency,
        bool collect, AnalysisBudget budget, CancellationToken token)
    {
        using var pe = new PEReader(image);
        var md = pe.GetMetadataReader();
        var entry = SelectHeap(md, key, token, budget.Charge);
        if (entry.IsNil) throw new Unsupported($"Missing implementation: {key}");
        CheckImplementation(md, key);
        using var other = dependency == null ? null : new PEReader(dependency.image);
        var reader = Reader(md, pe, token, null, budget.Charge, collect ? [] : null, dependency, other, null);
        return reader.Sequence(entry, key, count, budget);
    }

    private sealed partial class HeapReader
    {
        internal HeapCallSequence Sequence(MethodDefinitionHandle entry, string key, int count, AnalysisBudget budget)
        {
            var (receiver, body) = CallEntry(entry);
            var dependencies = new HashSet<Dependency>();
            var (name, args, _, instance) = Signature(entry, key, dependencies, sequence: true);
            key = HeapKey.Format(name, args, instance);
            dependencies.Add(new(key, imageOwner.Version, EvidenceKind.IL));

            // At every step each slot denotes exactly its origin, with the
            // same position in every run reaching this step. A type match
            // alone never identifies the receiver. No call receives an
            // address of an argument slot or a pointer into this stack.
            var stack = new List<HeapStackValue>();
            var calls = new List<HeapBoundCall>();
            var il = body.GetILReader();
            while (calls.Count < count)
            {
                budget.Charge();
                if (il.RemainingBytes == 0) throw new Unsupported("End of method before requested call");
                int offset = il.Offset;
                int value = il.ReadByte();
                if (value == 0xfe) value = 0xfe00 | il.ReadByte();
                var op = (ILOpCode)value;
                if (op == ILOpCode.Nop) continue;
                int arg = op switch
                {
                    >= ILOpCode.Ldarg_0 and <= ILOpCode.Ldarg_3 => value - (int)ILOpCode.Ldarg_0,
                    ILOpCode.Ldarg_s => il.ReadByte(),
                    ILOpCode.Ldarg => il.ReadUInt16(),
                    _ => -1
                };
                if (arg >= 0 && arg < args.Length)
                {
                    stack.Add(new(args[arg], arg, null));
                    continue;
                }
                if (op is not (ILOpCode.Callvirt or ILOpCode.Call) || stack.Count == 0 || stack[^1].Argument != 0)
                    throw new Unsupported($"IL_{offset:x4}: expected a call on the original receiver");
                var slot = (MethodDefinitionHandle)Operand(ref il, HandleKind.MethodDefinition);
                var declaration = md.GetMethodDefinition(slot);
                MethodDefinitionHandle target;
                string result;
                if (declaration.Attributes.HasFlag(MethodAttributes.Virtual))
                {
                    if (op != ILOpCode.Callvirt) throw new Unsupported("Direct call to a virtual method");
                    target = Dispatch(receiver, slot, key);
                    result = VirtualResult(slot, key, dependencies, sequence: true);
                }
                else
                {
                    var direct = Signature(slot, key, dependencies, sequence: true);
                    if (!direct.Instance || direct.Parameters.Length != 1 ||
                        !Derives(args[0], direct.Parameters[0]))
                        throw new Unsupported("Expected a parameterless call on this");
                    target = slot;
                    result = direct.Result;
                }
                stack.RemoveAt(stack.Count - 1);
                if (result != "void") stack.Add(new(result, null, calls.Count));
                calls.Add(new(offset, il.Offset, op == ILOpCode.Callvirt,
                    CallReference(slot, dependencies), MetadataTokens.GetToken(slot),
                    CallReference(target, dependencies), MetadataTokens.GetToken(target), result));
            }

            foreach (var item in Schema())
                if (item.ImportedVersion != null)
                    dependencies.Add(new(item.Name, item.ImportedVersion, EvidenceKind.ImplementationType));
            foreach (var item in prerequisites ?? [])
                dependencies.Add(new(item.TypeName + ".cctor", item.Version, EvidenceKind.AssumedInitialization));
            budget.Charge(calls.Count + stack.Count + dependencies.Count);
            return new(key, [.. calls], [.. stack], [.. dependencies],
                prerequisites == null ? [] : [.. prerequisites.OrderBy(t => t.TypeName, StringComparer.Ordinal)], budget.Work);
        }

        private string OpaqueValue(EntityHandle handle, HashSet<Dependency> dependencies)
        {
            var (owner, type) = Definition(handle);
            string name = owner.ValueDefinition(type, 0);
            var opposite = owner == this ? imports?.Image : imageOwner;
            if (opposite != null && !opposite.FindHeapType(name, charge).IsNil)
                throw new Unsupported($"Ambiguous value type {name}");
            dependencies.Add(new(name, owner.Image.Version, EvidenceKind.ImplementationType));
            return name;
        }
    }
}
