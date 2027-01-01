using System.Reflection.Metadata;

namespace Immutive.SemanticsAnalysis;

internal static class IlDecoder
{
    internal static Instruction[] Decode(MetadataReader md, BlobReader il, string key,
        bool[] byRef, bool[] booleanLocals, CancellationToken token, WordKind? word)
    {
        bool words = word.HasValue;
        bool wide = word is WordKind.Int64 or WordKind.UInt64;
        var code = new List<Instruction>();
        var offsets = new Dictionary<int, int>();
        while (il.RemainingBytes > 0)
        {
            token.ThrowIfCancellationRequested();
            offsets.Add(il.Offset, code.Count);
            string location = $"{key} IL_{il.Offset:x4}";
            int value = il.ReadByte();
            if (value == 0xfe) value = 0xfe00 | il.ReadByte();
            var op = (ILOpCode)value;
            if (op.IsBranch())
            {
                // The displacement is relative to the end of the operand.
                int delta = op.GetBranchOperandSize() == 1 ? il.ReadSByte() : il.ReadInt32();
                Branch(code, location, op.GetLongBranch(), checked(il.Offset + delta), words);
                continue;
            }

            Instruction instruction = op switch
            {
                ILOpCode.Nop => new(Op.Nop, location),
                ILOpCode.Ldc_i4_m1 => new(Op.Constant, location, -1),
                >= ILOpCode.Ldc_i4_0 and <= ILOpCode.Ldc_i4_8 => new(Op.Constant, location, op - ILOpCode.Ldc_i4_0),
                ILOpCode.Ldc_i4_s => new(Op.Constant, location, il.ReadSByte()),
                ILOpCode.Ldc_i4 => new(Op.Constant, location, il.ReadInt32()),
                ILOpCode.Ldc_i8 when words => new(Op.Constant64, location, Bits: il.ReadUInt64()),
                ILOpCode.Conv_i8 when words => new(Op.SignExtend, location),
                ILOpCode.Conv_u8 when words => new(Op.ZeroExtend, location),
                >= ILOpCode.Ldarg_0 and <= ILOpCode.Ldarg_3 => new(Op.Argument, location, op - ILOpCode.Ldarg_0),
                ILOpCode.Ldarg_s => new(Op.Argument, location, il.ReadByte()),
                ILOpCode.Ldarg => new(Op.Argument, location, il.ReadUInt16()),
                ILOpCode.Ldarga_s => new(Op.ArgumentAddress, location, il.ReadByte()),
                ILOpCode.Ldarga => new(Op.ArgumentAddress, location, il.ReadUInt16()),
                ILOpCode.Starg_s => new(Op.StoreArgument, location, il.ReadByte()),
                ILOpCode.Starg => new(Op.StoreArgument, location, il.ReadUInt16()),
                >= ILOpCode.Ldloc_0 and <= ILOpCode.Ldloc_3 => new(Op.Local, location, op - ILOpCode.Ldloc_0),
                ILOpCode.Ldloc_s => new(Op.Local, location, il.ReadByte()),
                ILOpCode.Ldloc => new(Op.Local, location, il.ReadUInt16()),
                ILOpCode.Ldloca_s => new(Op.LocalAddress, location, il.ReadByte()),
                ILOpCode.Ldloca => new(Op.LocalAddress, location, il.ReadUInt16()),
                >= ILOpCode.Stloc_0 and <= ILOpCode.Stloc_3 => new(Op.StoreLocal, location, op - ILOpCode.Stloc_0),
                ILOpCode.Stloc_s => new(Op.StoreLocal, location, il.ReadByte()),
                ILOpCode.Stloc => new(Op.StoreLocal, location, il.ReadUInt16()),
                ILOpCode.Ldind_i4 when !wide => new(Op.Read, location),
                ILOpCode.Ldind_u4 when words && !wide => new(Op.Read, location),
                ILOpCode.Stind_i4 when !wide => new(Op.Write, location),
                ILOpCode.Ldind_i8 when wide => new(Op.Read64, location),
                ILOpCode.Stind_i8 when wide => new(Op.Write64, location),
                ILOpCode.Dup => new(Op.Dup, location),
                ILOpCode.Pop => new(Op.Pop, location),
                ILOpCode.Add => new(Op.Add, location),
                ILOpCode.Add_ovf => new(Op.AddChecked, location),
                ILOpCode.Add_ovf_un when words => new(Op.AddCheckedUnsigned, location),
                ILOpCode.Sub => new(Op.Sub, location),
                ILOpCode.Sub_ovf => new(Op.SubChecked, location),
                ILOpCode.Sub_ovf_un when words => new(Op.SubCheckedUnsigned, location),
                ILOpCode.Mul => new(Op.Mul, location),
                ILOpCode.Mul_ovf => new(Op.MulChecked, location),
                ILOpCode.Neg => new(Op.Neg, location),
                ILOpCode.Shl when words => new(Op.Shl, location),
                ILOpCode.Shr when words => new(Op.Shr, location),
                ILOpCode.Shr_un when words => new(Op.ShrUnsigned, location),
                ILOpCode.Div when words => new(Op.Div, location),
                ILOpCode.Div_un when words => new(Op.DivUnsigned, location),
                ILOpCode.Rem when words => new(Op.Rem, location),
                ILOpCode.Rem_un when words => new(Op.RemUnsigned, location),
                ILOpCode.And when words => new(Op.And, location),
                ILOpCode.Or when words => new(Op.Or, location),
                ILOpCode.Xor when words => new(Op.Xor, location),
                ILOpCode.Not when words => new(Op.Not, location),
                ILOpCode.Ceq => new(Op.Equal, location),
                ILOpCode.Clt => new(Op.Less, location),
                ILOpCode.Cgt => new(Op.Greater, location),
                ILOpCode.Clt_un when words => new(Op.LessUnsigned, location),
                ILOpCode.Cgt_un when words => new(Op.GreaterUnsigned, location),
                ILOpCode.Call => IlModule.Call(md, il.ReadInt32(), location, word),
                ILOpCode.Ret => new(Op.Return, location),
                _ => throw new Unsupported($"{location}: unsupported IL opcode {op}")
            };
            if (instruction.Code is Op.ArgumentAddress or Op.StoreArgument && byRef[instruction.Operand])
                throw new Unsupported($"{location}: reassignment or address of a ref parameter");
            if (instruction.Code == Op.LocalAddress && booleanLocals[instruction.Operand])
                throw new Unsupported($"{location}: address of a non-int local");
            code.Add(instruction);
        }

        // A compare-and-branch can expand into two instructions. Resolve every
        // destination only after establishing the IL offset of each original op.
        for (int i = 0; i < code.Count; i++)
        {
            var instruction = code[i];
            if (instruction.Code is not (Op.Branch or Op.IfTrue or Op.IfFalse)) continue;
            if (!offsets.TryGetValue(instruction.Operand, out int target))
                throw new Unsupported($"{instruction.Location}: invalid branch target");
            code[i] = instruction with { Operand = target };
        }
        return code.ToArray();
    }

    private static void Branch(List<Instruction> code, string location, ILOpCode op, int target, bool words)
    {
        (Op? comparison, Op branch) = op switch
        {
            ILOpCode.Br => ((Op?)null, Op.Branch),
            ILOpCode.Brtrue => (null, Op.IfTrue),
            ILOpCode.Brfalse => (null, Op.IfFalse),
            ILOpCode.Beq => (Op.Equal, Op.IfTrue),
            ILOpCode.Bne_un => (Op.Equal, Op.IfFalse),
            ILOpCode.Blt => (Op.Less, Op.IfTrue),
            ILOpCode.Bge => (Op.Less, Op.IfFalse),
            ILOpCode.Bgt => (Op.Greater, Op.IfTrue),
            ILOpCode.Ble => (Op.Greater, Op.IfFalse),
            ILOpCode.Blt_un when words => (Op.LessUnsigned, Op.IfTrue),
            ILOpCode.Bge_un when words => (Op.LessUnsigned, Op.IfFalse),
            ILOpCode.Bgt_un when words => (Op.GreaterUnsigned, Op.IfTrue),
            ILOpCode.Ble_un when words => (Op.GreaterUnsigned, Op.IfFalse),
            _ => throw new Unsupported($"{location}: unsupported IL branch {op}")
        };
        if (comparison.HasValue) code.Add(new Instruction(comparison.Value, location));
        code.Add(new Instruction(branch, location, target));
    }
}
