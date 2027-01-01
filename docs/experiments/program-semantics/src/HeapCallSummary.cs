using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>A prefix ending immediately after the first virtual call. Returned
/// refers to that call only. Reference is the value at ResultField, or the
/// reference result itself when there is no wrapper. A successful null value
/// is HeapValue.Null. Missing information has no exit state.</summary>
public sealed class HeapCallResult
{
    public HeapOutcome Outcome => Reason != null ? HeapOutcome.Unknown :
        Exception != null ? HeapOutcome.Threw : HeapOutcome.Returned;
    public HeapValue? Reference { get; }
    public HeapState? After { get; }
    public string? Exception { get; }
    public ImmutableArray<HeapAccess> Accesses { get; }
    public string? Reason { get; }

    internal HeapCallResult(string? reason, ImmutableArray<HeapAccess> accesses = default,
        HeapState? after = null, HeapValue? reference = null, string? exception = null) =>
        (Reason, Accesses, After, Reference, Exception) =
            (reason, accesses.IsDefault ? [] : accesses, after, reference, exception);
}

/// <summary>Conditional read-only relation from a null-checked IL entry up to
/// Site.ContinuationOffset. Complete describes the relation under its guard.
/// No claim about whether such an input is reachable or what follows it.</summary>
public sealed class HeapCallSummary : ISemanticSummary
{
    public HeapCallSite Site { get; }
    public string Method => Site.Method;
    public HeapModel Model => HeapModel.ImplementationIL;
    public string ExecutionAssumptions => Summary.Assumptions +
        " Trusted compatible Roslyn IL images with exact binding, sequential execution, valid typed heaps," +
        " ordinary disjoint fields, evaluated arguments and a null-checked instance entry." +
        " No effects or failures from loading, JIT compilation or early initialization of types in unexamined code." +
        " Normal return is guaranteed for a non-null receiver when the read is unguarded or the field is non-null." +
        " On a failed read guard the known prefix ends after the read.";
    public ImmutableArray<Dependency> Dependencies { get; }
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public long Work { get; }

    private readonly ImmutableArray<HeapRead> reads;
    private readonly HeapField? resultField;
    private readonly bool guarded;
    private readonly ImmutableHashSet<string>? compatible;

    /// <summary>Reads in order on normal return. The external heap is unchanged
    /// on that exit and on a null receiver fault.</summary>
    public ImmutableArray<HeapRead> Reads => Complete ? reads : throw new InvalidOperationException(Reason);
    /// <summary>Entry path identifying the returned reference.</summary>
    public HeapPath ReturnSource => Reads[0].Path;
    /// <summary>Storage in the returned value type, or null for a reference result.</summary>
    public HeapField? ResultField => Complete ? resultField : throw new InvalidOperationException(Reason);
    /// <summary>A sufficient restriction on the read value. A failed guard
    /// says nothing about subsequent behavior, including possible writes.</summary>
    public bool RequiresNonNullValue => Complete ? guarded : throw new InvalidOperationException(Reason);

    internal HeapCallSummary(HeapCallSite site, string reason, long work) =>
        (Site, Dependencies, Reason, Work) = (site, site.Dependencies, reason, work);

    internal HeapCallSummary(HeapCallSite site, HeapRead read, HeapField? field, bool guarded,
        ImmutableHashSet<string> compatible, ImmutableArray<Dependency> dependencies, long work)
    {
        Site = site;
        reads = [read];
        resultField = field;
        this.guarded = guarded;
        this.compatible = compatible;
        Dependencies = dependencies;
        Work = work;
    }

    /// <summary>Replay on the observed part of the entry heap. Runtime types
    /// outside the validated schema have no membership proof.</summary>
    public HeapCallResult Evaluate(HeapState state, HeapValue receiver)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!Complete) return new(Reason);
        if (receiver == HeapValue.Null)
            return new(null, after: state, exception: nameof(NullReferenceException));
        if (receiver.IsInteger || !state.Types.TryGetValue(receiver.ObjectId, out var type) || type != Site.ReceiverType)
            return new("Expected the exact sealed receiver type");
        var source = ReturnSource.Fields[0];
        string key = source.DeclaringType == type ? source.Name : source.DeclaringType + "." + source.Name;
        var location = HeapLocation.Field(receiver.ObjectId, key);
        if (!state.Data.TryGetValue(location, out var value) && !state.Defaults.Contains(receiver.ObjectId))
            return new("Missing entry field " + key);
        if (value.IsInteger || value != HeapValue.Null &&
            (!state.Types.TryGetValue(value.ObjectId, out var actual) || !compatible!.Contains(actual)))
            return new("Missing or incompatible runtime type for " + key);

        HeapAccess read = new(location, false, value, true, reads[0].Site, [location]);
        if (guarded && value == HeapValue.Null)
            return new("Null value takes the unmodeled branch after the read", [read]);
        return new(null, [read], state, value);
    }
}
