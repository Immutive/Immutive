using System;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using static System.Reflection.Metadata.ILOpCode;

// Trusted, well-bound compiler IL from a primary implementation image without module
// initializers. Direct entry, initialized environment and explicit operations (#690).
// Neither the target nor its dependencies are loaded. All four questions ask for
// absence. true = excluded, false = successful witness, null = unlabelled.
internal readonly record struct StorageTruth(bool? Read, bool? Write, bool? BodyRead, bool? BodyWrite, string Rule, int? Offset = null);

internal static class StorageOracle
{
    internal static StorageTruth Label(
        PEReader pe, MetadataReader md, MethodDefinitionHandle entry)
    {
        var method = md.GetMethodDefinition(entry);
        if (method.RelativeVirtualAddress == 0 ||
            (method.Attributes & (MethodAttributes.Abstract | MethodAttributes.PinvokeImpl)) != 0 ||
            (method.ImplAttributes & (MethodImplAttributes.CodeTypeMask | MethodImplAttributes.ManagedMask |
                MethodImplAttributes.InternalCall | MethodImplAttributes.ForwardRef | MethodImplAttributes.Synchronized)) != 0)
            return new(null, null, null, null, "unsupported");

        var body = pe.GetMethodBody(method.RelativeVirtualAddress);
        if (!body.ExceptionRegions.IsEmpty || body.GetILReader().Length == 0)
            return new(null, null, null, null, "unsupported");
        bool instance = (method.Attributes & MethodAttributes.Static) == 0;
        if (!HasInput(md, method, instance, out bool vector))
            return new(null, null, null, null, "input-unknown");

        var (noRead, noWrite, calls) = Exclude(body.GetILReader(), out _);
        var (reads, witness, offset) = Witness(md, method.GetDeclaringType(), instance, vector, body.GetILReader());
        if ((reads == true && noRead) || (reads == false && noWrite))
            throw new InvalidOperationException("A successful access contradicts its exclusion.");
        bool? bodyRead = reads == true ? false : noRead ? true : null;
        bool? bodyWrite = reads == false ? false : noWrite ? true : null;
        string rule = calls ? "body" : "leaf";
        if (reads.HasValue)
            rule = noRead || noWrite ? rule + "+" + witness : witness;
        else if (!noRead && !noWrite)
            rule = "unknown";
        // A witnessed access belongs to both scopes. With calls, absence in this
        // activation gives no information about absence in its descendants.
        return new(calls && bodyRead == true ? null : bodyRead,
                   calls && bodyWrite == true ? null : bodyWrite, bodyRead, bodyWrite, rule, offset);
    }

    // The entire body must belong to this language. Every possible visit,
    // even in a loop or before an exception, is then to one of the decoded opcodes.
    // An occurrence can only REMOVE an absence label. Operands are never opcodes.
    internal static (bool NoRead, bool NoWrite, bool Calls) Exclude(BlobReader il, out ILOpCode? unsupported,
        bool localAddresses = false, Action<ILOpCode, int>? transfer = null)
    {
        unsupported = null;
        bool noRead = true, noWrite = true, calls = false;
        while (il.RemainingBytes > 0)
        {
            var op = (ILOpCode)il.ReadByte();
            if (op == (ILOpCode)0xfe)
                op = (ILOpCode)(0xfe00 | il.ReadByte());
            int width;
            switch (op)
            {
                case Nop or >= Ldarg_0 and <= Stloc_3 or >= Ldnull and <= Ldc_i4_8:
                case Dup or Pop or Ret or Throw or >= Add and <= Conv_u8 or >= Ceq and <= Clt_un:
                case Conv_i or Conv_u or Conv_u1 or Conv_u2 or Conv_r_un:
                    width = 0; break;
                case Ldarg_s or Starg_s or Ldloc_s or Stloc_s or Ldc_i4_s:
                    width = 1; break;
                case Ldarg or Starg or Ldloc or Stloc:
                    width = 2; break;
                // Obtaining a managed pointer to a local/argument is outside
                // this observation. Indirect uses below are still observable.
                case Ldarga_s or Ldloca_s when localAddresses:
                    width = 1; break;
                case Ldarga or Ldloca when localAddresses:
                    width = 2; break;
                case Ldc_i4 or Ldc_r4 or Ldstr or Castclass or Isinst or Newarr:
                    width = 4; break;
                case Ldc_i8 or Ldc_r8:
                    width = 8; break;
                case Call or Callvirt or Newobj:
                    var operand = il.ReadInt32();
                    transfer?.Invoke(op, operand);
                    calls = true;
                    continue;
                case Ldfld or Ldsfld or Ldelem or Ldobj:
                    noRead = false; width = 4; break;
                case Stfld or Stsfld or Stelem or Stobj:
                    noWrite = false; width = 4; break;
                case Ldlen or >= Ldelem_i1 and <= Ldelem_ref or >= Ldind_i1 and <= Ldind_ref:
                    noRead = false; width = 0; break;
                case Stind_i or >= Stelem_i and <= Stelem_ref or >= Stind_ref and <= Stind_r8:
                    noWrite = false; width = 0; break;
                default:
                    if (!op.IsBranch())
                    {
                        unsupported = op;
                        return default;
                    }
                    width = op.GetBranchOperandSize(); break;
            }
            if (width > il.RemainingBytes) return default;
            il.Offset += width;
        }
        return (noRead, noWrite, calls);
    }

    // Require a nonempty direct-entry domain even for universal claims.
    private static bool HasInput(MetadataReader md, MethodDefinition method, bool instance, out bool vector)
    {
        vector = false;
        var type = md.GetTypeDefinition(method.GetDeclaringType());
        if ((method.Attributes & MethodAttributes.SpecialName) != 0 ||
            type.GetGenericParameters().Count != 0 || method.GetGenericParameters().Count != 0 ||
            (type.Attributes & (TypeAttributes.Interface | TypeAttributes.Import | TypeAttributes.ExplicitLayout)) != 0 ||
            (instance && (type.Attributes & TypeAttributes.Abstract) != 0) ||
            type.BaseType.Kind != HandleKind.TypeReference)
            return false;
        var parent = md.GetTypeReference((TypeReferenceHandle)type.BaseType);
        if (!md.StringComparer.Equals(parent.Namespace, "System") || !md.StringComparer.Equals(parent.Name, "Object"))
            return false;

        // Concrete receiver of its exact class, zero scalars, null references.
        // For array witnesses the first argument is instead an exact length-one vector.
        var sig = md.GetBlobReader(method.Signature);
        if (sig.ReadByte() != (instance ? 0x20 : 0x00)) return false;
        int count = sig.ReadCompressedInteger();
        if (!SimpleType(ref sig, true, out _)) return false;
        for (int i = 0; i < count; ++i)
        {
            if (!SimpleType(ref sig, false, out bool array)) return false;
            if (i == 0) vector = array;
        }
        return sig.RemainingBytes == 0;
    }

    // A separate, straight-line proof of one successful access. Unchecked suffixes
    // (including calls) cannot undo a completed event. Patterns consume only
    // one-byte instructions without operands up to the access itself.
    private static (bool? Reads, string Rule, int? Offset) Witness(
        MetadataReader md, TypeDefinitionHandle owner, bool instance, bool vector, BlobReader il)
    {
        ILOpCode first;
        do first = Next(ref il); while (first == Nop && il.RemainingBytes != 0);
        if (first == Ldsfld && OwnField(md, owner, il, true, false)) return (true, "static-read", il.Offset - 1);
        var second = Next(ref il);
        if (Value(first) && second == Stsfld && OwnField(md, owner, il, true, true)) return (false, "static-write", il.Offset - 1);
        if (instance && first == Ldarg_0 && second == Ldfld && OwnField(md, owner, il, false, false))
            return (true, "this-read", il.Offset - 1);
        bool array = vector && first == (instance ? Ldarg_1 : Ldarg_0);
        if (array && second == Ldlen) return (true, "length-read", il.Offset - 1);
        var third = Next(ref il);
        if (instance && first == Ldarg_0 && Value(second) && third == Stfld && OwnField(md, owner, il, false, true))
            return (false, "this-write", il.Offset - 1);

        if (!array || second != Ldc_i4_0) return (null, "", null);
        if (third is >= Ldelem_i1 and <= Ldelem_r8) return (true, "element-read", il.Offset - 1);
        if (Value(third) && Next(ref il) is >= Stelem_i and <= Stelem_r8) return (false, "element-write", il.Offset - 1);
        return (null, "", null);
    }

    private static ILOpCode Next(ref BlobReader il) =>
        il.RemainingBytes == 0 ? Nop : (ILOpCode)il.ReadByte();

    private static bool Value(ILOpCode op) =>
        op is >= Ldarg_0 and <= Ldarg_3 or >= Ldnull and <= Ldc_i4_8;

    internal static bool OwnField(MetadataReader md, TypeDefinitionHandle owner, BlobReader il, bool shared, bool write)
    {
        if (il.RemainingBytes < 4) return false;
        var handle = MetadataTokens.EntityHandle(il.ReadInt32());
        if (handle.Kind != HandleKind.FieldDefinition || handle.IsNil) return false;
        var field = md.GetFieldDefinition((FieldDefinitionHandle)handle);
        return field.GetDeclaringType() == owner && ((field.Attributes & FieldAttributes.Static) != 0) == shared &&
            (field.Attributes & FieldAttributes.Literal) == 0 && (!write || (field.Attributes & FieldAttributes.InitOnly) == 0);
    }

    internal static bool SimpleType(ref BlobReader sig, bool result, out bool vector)
    {
        // ECMA-335 II.23.1.16. Preserve CLASS vs VALUETYPE, reject type specifications.
        byte tag = sig.ReadByte();
        vector = tag == 0x1d;
        if (vector) tag = sig.ReadByte();
        if (tag is >= 0x02 and <= 0x0d) return true; // Boolean through Double
        if (vector) return false;
        if (tag == 0x12) return sig.ReadTypeHandle().Kind is HandleKind.TypeDefinition or HandleKind.TypeReference;
        return tag is 0x0e or 0x1c || (result && tag == 0x01); // String, Object, Void
    }
}
