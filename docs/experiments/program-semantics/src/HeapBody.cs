using System.Text.Json.Serialization;

namespace Immutive.SemanticsAnalysis;

// Ordered transformers for the heap fragment only. Taking an address checks
// its receiver now. A StoreField checks it after the value has been computed.
internal enum HeapOp
{
    Constant, Null, Argument, StoreArgument, Local, StoreLocal, Dup, Pop,
    Add, AddChecked, Sub, SubChecked, Less, Greater, Not, Shr, ShrMasked,
    ReserveObject, InitializeObject, NewObject, NewArray,
    Field, FieldAddress, StoreField, Static, StaticAddress, StoreStatic,
    Element, ElementAddress, StoreElement, Read, Write, Call, Return, Branch,
    Nop, Length, ArgumentAddress, LocalAddress, Equal, BranchTrue, BranchFalse, Recur, And, Or, Xor, GreaterUnsigned,
    CastClass, IsInstance, Switch
}

// An admitted constructor can only copy already evaluated arguments to its
// fresh receiver, in order. The argument index excludes the implicit receiver.
internal sealed record HeapInitialization(int Argument, string Field, string Type, string Site);

// All targets are statically bound. Checked models a C# instance call
// or IL callvirt to a nonvirtual MethodDef. Direct models IL call.
internal enum HeapDispatch { Static, Checked, Direct }

internal sealed record HeapInstruction(HeapOp Op, string Site, int Index = 0,
    string? Name = null, string? Type = null, string? Assembly = null, string[]? Parameters = null,
    HeapInitialization[]? Initializations = null, int? DefinitionToken = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] HeapDispatch Dispatch = HeapDispatch.Static,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[]? Targets = null);

// Each edge is checked in the defining compilation or image. A null
// parent ends the local chain immediately below System.Object.
internal sealed record HeapClass(string Name, string? Parent, bool Abstract,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ImportedVersion = null);

internal sealed record HeapBody(string Key, string Version, string[] Parameters,
    string Result, int Locals, HeapInstruction[] Code, string[]? DeclaredTypes = null, int? DefinitionToken = null,
    string[]? ExternalTypes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Instance = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HeapClass[]? Classes = null)
{
    // Both front ends may produce a Double only as the final field read
    // or forwarding call. Check consumers even in a non-Double caller.
    // For example ceq of a Double with itself is false for NaN.
    internal void CheckScalarReads()
    {
        bool scalar = Result == "double";
        if (scalar && Code is not [.., { Op: HeapOp.Field or HeapOp.Call, Type: "double" }, { Op: HeapOp.Return }])
            throw new Unsupported($"{Key}: expected a terminal Double read");
        for (int i = 0; i < Code.Length; i++)
        {
            var step = Code[i];
            if (step.Type == "double" && (!scalar || i != Code.Length - 2) ||
                scalar && i < Code.Length - 2 && step.Op is not
                    (HeapOp.Nop or HeapOp.Argument or HeapOp.Field or HeapOp.Call))
                throw new Unsupported($"{step.Site}: unsupported Double computation");
        }
    }

    // The new body still has Call at a self edge. ResolveHeap and the linker
    // must independently validate that edge before the old summary can be used.
    internal bool SameTranslation(HeapBody old)
    {
        static bool Equal<T>(T[]? a, T[]? b) =>
            ReferenceEquals(a, b) || a != null && b != null && a.AsSpan().SequenceEqual(b);
        if (Key != old.Key || Instance != old.Instance || Result != old.Result || Locals != old.Locals ||
            DefinitionToken != old.DefinitionToken || DefinitionToken != null && Version != old.Version ||
            !Equal(Parameters, old.Parameters) || !Equal(DeclaredTypes, old.DeclaredTypes) ||
            !Equal(Classes, old.Classes) || !Equal(ExternalTypes, old.ExternalTypes) || Code.Length != old.Code.Length) return false;
        for (int i = 0; i < Code.Length; i++)
        {
            var a = Code[i];
            var b = old.Code[i];
            var op = b.Op == HeapOp.Recur ? HeapOp.Call : b.Op;
            if (a.Op != op || a.Dispatch != b.Dispatch || a.Site != b.Site || a.Index != b.Index || a.Name != b.Name ||
                a.Type != b.Type || a.Assembly != b.Assembly || a.DefinitionToken != b.DefinitionToken ||
                !Equal(a.Parameters, b.Parameters) || !Equal(a.Initializations, b.Initializations) ||
                !Equal(a.Targets, b.Targets)) return false;
        }
        return true;
    }
}
