using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>Null, a positive object identity, or an Int32. The default value is null.</summary>
public readonly record struct HeapValue
{
    private readonly int payload;
    public bool IsInteger { get; }
    // Enum fields use the already extended evaluation-stack value. UInt32
    // uses the same bit pattern as Int32, without changing the public cell.
    internal static bool Numeric(string type) =>
        type is "int" or "double" or "<bool>" or "<i1>" or "<u1>" or "<i2>" or "<u2>" or "<i4>" or "<u4>";

    // A Double has no points-to edges, but no concrete HeapValue encodes it.
    internal bool Fits(string type) => IsInteger && type switch
    {
        "int" or "<i4>" or "<u4>" => true,
        "<bool>" => payload is 0 or 1,
        "<i1>" => payload is >= sbyte.MinValue and <= sbyte.MaxValue,
        "<u1>" => payload is >= 0 and <= byte.MaxValue,
        "<i2>" => payload is >= short.MinValue and <= short.MaxValue,
        "<u2>" => payload is >= 0 and <= ushort.MaxValue,
        _ => false
    };
    private HeapValue(int payload, bool integer) => (this.payload, IsInteger) = (payload, integer);
    public static HeapValue Null => default;
    public static HeapValue Ref(int id) => id > 0 ? new(id, false) : throw new ArgumentOutOfRangeException(nameof(id));
    public static HeapValue Int(int value) => new(value, true);
    public int Integer => IsInteger ? payload : throw new InvalidOperationException("Expected Int32");
    public int ObjectId => !IsInteger ? payload : throw new InvalidOperationException("Expected a reference");
    public override string ToString() => IsInteger ? payload.ToString() : payload == 0 ? "null" : $"#{payload}";
}

public enum HeapLocationKind { Field, Static, Element, Argument, Length }

public readonly record struct HeapLocation
{
    public HeapLocationKind Kind { get; }
    public int ObjectId { get; }
    public string? Name { get; }
    public int Index { get; }
    private HeapLocation(HeapLocationKind kind, int id, string? name, int index) =>
        (Kind, ObjectId, Name, Index) = (kind, id, name, index);
    public static HeapLocation Field(int id, string name) => new(HeapLocationKind.Field, id, name, 0);
    public static HeapLocation Static(string name) => new(HeapLocationKind.Static, 0, name, 0);
    public static HeapLocation Element(int id, int index) => new(HeapLocationKind.Element, id, null, index);
    public static HeapLocation Argument(int index) => new(HeapLocationKind.Argument, 0, null, index);
    public static HeapLocation Length(int id) => new(HeapLocationKind.Length, id, null, 0);
}

/// <summary>Immutable sparse heap. Describe objects before linking them.
/// Unspecified entry fields are unknown. New arrays and fresh objects are zero-initialized.</summary>
public sealed class HeapState
{
    internal ImmutableDictionary<int, string> Types { get; private init; } = ImmutableDictionary<int, string>.Empty;
    internal ImmutableDictionary<HeapLocation, HeapValue> Data { get; private init; } =
        ImmutableDictionary<HeapLocation, HeapValue>.Empty;
    internal ImmutableHashSet<int> Defaults { get; private init; } = [];
    internal int LastId { get; private init; }

    public HeapState Object(int id, string type)
    {
        if (string.IsNullOrEmpty(type) || HeapKey.Reserved(type) || type is "int[]" or "ref int")
            throw new ArgumentException("Expected a class name", nameof(type));
        return Declare(id, type);
    }

    /// <summary>Declare an opaque string reference. Distinct identities may
    /// have equal contents. No content or interning facts are provided.</summary>
    public HeapState String(int id) => Declare(id, "string");

    private HeapState Declare(int id, string type)
    {
        if (id <= 0 || Types.ContainsKey(id)) throw new ArgumentException("Expected a new positive identity", nameof(id));
        return new() { Types = Types.Add(id, type), LastId = Math.Max(LastId, id), Data = Data, Defaults = Defaults };
    }

    internal HeapState Fresh(int id, string type) => new()
    {
        Types = Types.Add(id, type), LastId = id, Data = Data, Defaults = Defaults.Add(id)
    };

    internal HeapState ZeroArray(int id, int length) =>
        Declare(id, "int[]").Set(HeapLocation.Length(id), HeapValue.Int(length));

    public HeapState Array(int id, params int[] elements)
    {
        var state = ZeroArray(id, elements.Length);
        for (int i = 0; i < elements.Length; i++)
            if (elements[i] != 0) state = state.Set(HeapLocation.Element(id, i), HeapValue.Int(elements[i]));
        return state;
    }

    /// <summary>Use the simple field name for a declaration on the runtime class.
    /// For inherited fields use the qualified declaring class and field name,
    /// for example "N.Base.Value", even if the field is not hidden.</summary>
    public HeapState Field(int id, string name, HeapValue value)
    {
        if (!Types.TryGetValue(id, out string? type) || type is "int[]" or "string")
            throw new ArgumentException("Expected an object identity", nameof(id));
        return Set(HeapLocation.Field(id, name), value);
    }

    public HeapState Static(string name, HeapValue value) => Set(HeapLocation.Static(name), value);
    /// <summary>Read an explicitly supplied or written field. For an unwritten
    /// field on a fresh object use the accessor matching its declaration.</summary>
    public HeapValue Field(int id, string name) => Data[HeapLocation.Field(id, name)];
    public int Int32Field(int id, string name) => InitialOrStored(id, name, HeapValue.Int(0)).Integer;
    public HeapValue ReferenceField(int id, string name)
    {
        var value = InitialOrStored(id, name, HeapValue.Null);
        return value.IsInteger ? throw new InvalidOperationException("Expected a reference field") : value;
    }
    private HeapValue InitialOrStored(int id, string name, HeapValue initial) =>
        Defaults.Contains(id) ? Data.GetValueOrDefault(HeapLocation.Field(id, name), initial) : Field(id, name);
    public HeapValue Static(string name) => Data[HeapLocation.Static(name)];
    public int Length(int id) => Data[HeapLocation.Length(id)].Integer;
    public int Element(int id, int index) => (uint)index < Length(id)
        ? Data.GetValueOrDefault(HeapLocation.Element(id, index), HeapValue.Int(0)).Integer
        : throw new ArgumentOutOfRangeException(nameof(index));

    internal HeapState Set(HeapLocation location, HeapValue value)
    {
        if (!value.IsInteger && value.ObjectId != 0 && !Types.ContainsKey(value.ObjectId))
            throw new ArgumentException("Dangling reference", nameof(value));
        return new() { Types = Types, LastId = LastId, Defaults = Defaults, Data = Data.SetItem(location, value) };
    }
}

public sealed record HeapAccess(HeapLocation Location, bool Write, HeapValue Value, bool External,
    string Site, ImmutableArray<HeapLocation> DataDependencies);

public enum HeapOutcome { Unknown, Returned, Threw, Diverged }

/// <summary>Successful value accesses are retained in order, including a known prefix
/// on Unknown. Only return and throw have exit states.</summary>
public sealed class HeapResult
{
    public HeapSummary Subject { get; }
    public HeapState Before { get; }
    public ImmutableArray<HeapValue> Arguments { get; }
    public string? Reason { get; }
    public bool Complete => Reason == null;
    public HeapOutcome Outcome => !Complete ? HeapOutcome.Unknown : Diverges ? HeapOutcome.Diverged :
        Exception != null ? HeapOutcome.Threw : HeapOutcome.Returned;
    /// <summary>First access in the repeating suffix. A suffix of length zero is silent.</summary>
    public int? CycleStart { get; }
    public bool Diverges => CycleStart.HasValue;
    public string? Exception { get; }
    public string? FaultSite { get; }
    public HeapValue? ReturnValue { get; }
    public HeapState After => after ?? throw new InvalidOperationException(Reason ?? "No exit on divergence");
    private readonly HeapState? after;
    public ImmutableArray<HeapAccess> Effects { get; }
    public ImmutableArray<HeapLocation> ReturnDependencies { get; }
    public ImmutableArray<HeapLocation> ControlDependencies { get; }
    /// <summary>Fresh identities in model order, including unescaped receivers
    /// allocated before a failing constructor argument under C# §12.8.17.2.1.
    /// This history makes no claim about physical allocation or GC liveness.</summary>
    public ImmutableArray<int> Allocated { get; }
    public ImmutableArray<int> Escaped { get; }

    internal HeapResult(HeapSummary subject, HeapState before, ImmutableArray<HeapValue> arguments,
        IEnumerable<HeapAccess> effects, IEnumerable<HeapLocation> control, IEnumerable<int> allocated,
        string? reason = null, HeapState? after = null, HeapValue? result = null, string? exception = null,
        string? faultSite = null, ImmutableArray<HeapLocation> data = default, ImmutableArray<int> escaped = default, int? cycleStart = null)
    {
        Subject = subject;
        Before = before;
        Arguments = arguments;
        Reason = reason;
        CycleStart = cycleStart;
        this.after = after;
        ReturnValue = result;
        Exception = exception;
        FaultSite = faultSite;
        Effects = [.. effects];
        ReturnDependencies = data.IsDefault ? [] : data;
        ControlDependencies = [.. control];
        Allocated = [.. allocated];
        Escaped = escaped.IsDefault ? [] : escaped;
    }
}
