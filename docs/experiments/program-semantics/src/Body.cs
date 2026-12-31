namespace Immutive.SemanticsAnalysis;

// Typed evaluation stack. Arguments hold either a private Int32 or an address.
// Branch targets are absolute indices in Code. No fall-through exceptional edges.
internal enum Op
{
    Nop, Constant, Argument, ArgumentAddress, StoreArgument, Local, LocalAddress, StoreLocal,
    Read, Write, Dup, Pop, Add, AddChecked, Sub, SubChecked, Mul, MulChecked, Neg,
    Equal, Less, Greater, Branch, IfTrue, IfFalse, Call, Clamp, Return, Unsupported
}

internal sealed record Instruction(Op Code, string Location, int Operand = 0, string? Target = null,
    string? Shape = null, string? Assembly = null);
internal sealed record Body(string Key, string Version, bool[] ByRef, int Locals, Instruction[] Code);
internal sealed class Unsupported(string message) : Exception(message);
