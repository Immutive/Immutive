namespace Immutive.SemanticsAnalysis;

public enum WordKind { Int32, UInt32, Int64, UInt64 }

// Arguments hold either a private integer or an address. Only the word
// interpreter admits non-I4 methods. Branch targets are absolute indices.
internal enum Op
{
    Nop, Constant, Argument, ArgumentAddress, StoreArgument, Local, LocalAddress, StoreLocal,
    Read, Write, Dup, Pop, Add, AddChecked, Sub, SubChecked, Mul, MulChecked, Neg,
    Equal, Less, Greater, Branch, IfTrue, IfFalse, Call, Clamp, Return, Unsupported,
    Constant64, And, Or, Xor, Not, AddCheckedUnsigned, SubCheckedUnsigned,
    LessUnsigned, GreaterUnsigned, SignExtend, ZeroExtend, Read64, Write64,
    Div, DivUnsigned, Rem, RemUnsigned, Shl, Shr, ShrUnsigned
}

internal sealed record Instruction(Op Code, string Location, int Operand = 0, string? Target = null,
    string? Shape = null, string? Assembly = null, ulong Bits = 0);
internal sealed record Body(string Key, string Version, bool[] ByRef, int Locals, Instruction[] Code,
    WordKind Kind = WordKind.Int32, bool[]? BooleanLocals = null,
    TypeInitialization? RequiredInitialization = null, bool Predicate = false);
internal sealed class Unsupported(string message) : Exception(message);
