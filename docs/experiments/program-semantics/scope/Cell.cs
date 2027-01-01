using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Reflection.Metadata;

// One valid, unshared ulong cell. Read only straight-line code from the
// isolated source fixture and its own trusted Release emit, never arbitrary PE.
internal sealed record Exit(string Guard, string? Result, string After, string Trace);

internal sealed class Cell
{
    private string guard = "true";
    private string cell = "x";
    private string trace = "";
    internal List<Exit> Exits { get; } = [];

    private string Read()
    {
        trace += "R";
        return cell;
    }

    private void Write(string value)
    {
        trace += "W";
        cell = value;
    }

    private string Sub(string a, string b, bool check)
    {
        if (check)
        {
            // Preserve earlier accesses but never perform the pending store on failure.
            Exits.Add(new($"(and {guard} (bvult {a} {b}))", null, cell, trace));
            guard = $"(and {guard} (bvuge {a} {b}))";
        }
        return $"(bvsub {a} {b})";
    }

    private static string Literal(ulong n) => $"#x{n:x16}";

    internal void FromSource(IBlockOperation body)
    {
        if (body.Operations is not [
            IVariableDeclarationGroupOperation { Declarations: [{
                Declarators: [{ Symbol: { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_UInt64 } local,
                    Initializer.Value: var first }] }] },
            IExpressionStatementOperation { Operation: ICompoundAssignmentOperation {
                Target: IParameterReferenceOperation { Parameter.Ordinal: 0 },
                OperatorKind: BinaryOperatorKind.And, OperatorMethod: null,
                InConversion.IsIdentity: true, OutConversion.IsIdentity: true, Value: var mask } },
            IReturnOperation { ReturnedValue: ILocalReferenceOperation { Local: var returned } }] ||
            !SymbolEqualityComparer.Default.Equals(local, returned))
            throw new NotSupportedException("unexpected statement or return");
        string saved = Value(first);
        Write($"(bvand {Read()} {Value(mask)})");
        Exits.Add(new(guard, saved, cell, trace));
    }

    private string Value(IOperation op)
    {
        if (op.Type?.SpecialType != SpecialType.System_UInt64)
            throw new NotSupportedException("expected ulong");
        return op switch
        {
            IParameterReferenceOperation { Parameter.Ordinal: 0 } => Read(),
            ILiteralOperation { ConstantValue.Value: ulong n } => Literal(n),
            IConversionOperation { OperatorMethod: null, ConstantValue.Value: ulong n,
                Operand: ILiteralOperation } => Literal(n),
            IBinaryOperation { OperatorMethod: null, IsLifted: false } b => b.OperatorKind switch
            {
                BinaryOperatorKind.And => $"(bvand {Value(b.LeftOperand)} {Value(b.RightOperand)})",
                BinaryOperatorKind.Or => $"(bvor {Value(b.LeftOperand)} {Value(b.RightOperand)})",
                BinaryOperatorKind.Subtract => Sub(Value(b.LeftOperand), Value(b.RightOperand), b.IsChecked),
                _ => throw new NotSupportedException(b.OperatorKind.ToString())
            },
            _ => throw new NotSupportedException(op.Kind.ToString())
        };
    }

    internal void FromIl(BlobReader reader)
    {
        var stack = new Stack<string>();
        const string address = "&0";
        string Word() => stack.Pop() is string s && s != address ? s : throw new InvalidOperationException();
        void Address()
        {
            if (stack.Pop() != address) throw new InvalidOperationException();
        }

        while (reader.RemainingBytes > 0)
        {
            var op = (ILOpCode)reader.ReadByte();
            switch (op)
            {
                case ILOpCode.Ldarg_0:
                    stack.Push(address);
                    break;
                case ILOpCode.Ldind_i8:
                    Address();
                    stack.Push(Read());
                    break;
                case ILOpCode.Stind_i8:
                    string value = Word();
                    Address();
                    Write(value);
                    break;
                case >= ILOpCode.Ldc_i4_0 and <= ILOpCode.Ldc_i4_8:
                    if ((ILOpCode)reader.ReadByte() != ILOpCode.Conv_i8)
                        throw new NotSupportedException("expected conv.i8");
                    stack.Push(Literal((ulong)(op - ILOpCode.Ldc_i4_0)));
                    break;
                case ILOpCode.And or ILOpCode.Or or ILOpCode.Sub or ILOpCode.Sub_ovf_un:
                    var right = Word();
                    var left = Word();
                    stack.Push(op switch
                    {
                        ILOpCode.And => $"(bvand {left} {right})",
                        ILOpCode.Or => $"(bvor {left} {right})",
                        _ => Sub(left, right, op == ILOpCode.Sub_ovf_un)
                    });
                    break;
                case ILOpCode.Ret when stack.Count == 1 && reader.RemainingBytes == 0:
                    Exits.Add(new(guard, Word(), cell, trace));
                    return;
                default:
                    throw new NotSupportedException(op.ToString());
            }
        }
        throw new InvalidOperationException("missing return");
    }
}
