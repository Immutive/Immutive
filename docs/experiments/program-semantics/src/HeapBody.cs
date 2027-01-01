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
    Nop, Length, ArgumentAddress, LocalAddress, Equal, BranchTrue, BranchFalse, Recur
}

// An admitted constructor can only copy already evaluated arguments to its
// fresh receiver, in order. The argument index excludes the implicit receiver.
internal sealed record HeapInitialization(int Argument, string Field, string Type, string Site);

internal sealed record HeapInstruction(HeapOp Op, string Site, int Index = 0,
    string? Name = null, string? Type = null, string? Assembly = null, string[]? Parameters = null,
    HeapInitialization[]? Initializations = null, int? DefinitionToken = null);

internal sealed record HeapBody(string Key, string Version, string[] Parameters,
    string Result, int Locals, HeapInstruction[] Code, string[]? DeclaredTypes = null, int? DefinitionToken = null,
    string[]? ExternalTypes = null);
