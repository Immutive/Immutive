using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using static System.Reflection.Metadata.ILOpCode;

// Independent of both traversals and their witnesses. Select every entry
// before checking whether its first field access must succeed on this prefix.
internal static class StorageFieldPrefixes
{
    private enum Step { Receiver, Other, Copy, Drop }
    private readonly record struct Hit(ILOpCode Operation, int Offset, int Field);

    internal static void Report(IEnumerable<(string Group, string Name, byte[] Bytes)> images)
    {
        CheckExamples();
        Console.WriteLine("group\timage\ttoken\tentry\treceiver\teh\top\toffset\tfield");
        foreach (var (group, name, bytes) in images)
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var md = pe.GetMetadataReader();
            StorageCalibration.CheckImplementation(md, name);
            var choices = StorageReceivers.Index(md);
            foreach (int token in StorageDemandScope.Select(md))
            {
                var method = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(token));
                var result = Inspect(pe, md, method, choices, out var input, out int receiver, out bool eh);
                Console.WriteLine($"{group}\t{name}\t{token:X8}\t{input}\t{receiver:X8}\t{(eh ? 1 : 0)}" +
                    $"\t{result?.Operation.ToString() ?? "?"}\t{result?.Offset ?? -1}\t{result?.Field ?? 0:X8}");
            }
        }
    }

    private static Hit? Inspect(PEReader pe, MetadataReader md, MethodDefinition m,
        Dictionary<TypeDefinitionHandle, TypeDefinitionHandle> choices,
        out string input, out int receiver, out bool eh)
    {
        input = "unsupported";
        receiver = 0;
        eh = false;
        const MethodImplAttributes allowed = MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization |
            MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization;
        if (m.RelativeVirtualAddress == 0 || (m.ImplAttributes & ~allowed) != 0 ||
            (m.Attributes & (MethodAttributes.Abstract | MethodAttributes.PinvokeImpl | MethodAttributes.SpecialName)) != 0)
            return null;
        var block = pe.GetMethodBody(m.RelativeVirtualAddress);
        eh = !block.ExceptionRegions.IsEmpty;
        var owner = m.GetDeclaringType();
        var (admitted, rule) = StorageEntries.Input(md, m);
        if (rule == "abstract" && choices.TryGetValue(owner, out var concrete))
        {
            (admitted, rule) = StorageEntries.Input(md, m, concrete);
            if (admitted) receiver = MetadataTokens.GetToken(concrete);
        }
        input = rule;
        if (!admitted) return null;

        // A valid method starts at offset zero, including when a try starts
        // there. No branch, handler entry, throwing operation or transfer is
        // traversed before the field instruction.
        bool instance = (m.Attributes & MethodAttributes.Static) == 0;
        var il = block.GetILReader();
        var steps = new List<Step>();
        while (il.RemainingBytes > 0)
        {
            int offset = il.Offset;
            int value = il.ReadByte();
            if (value == 0xfe) value = 0xfe00 | il.ReadByte();
            var op = (ILOpCode)value;
            switch (op)
            {
                case Nop: break;
                case Dup: steps.Add(Step.Copy); break;
                case Pop: steps.Add(Step.Drop); break;
                case >= Ldarg_0 and <= Ldarg_3: Arg(value - (int)Ldarg_0); break;
                case Ldarg_s: Arg(il.ReadByte()); break;
                case Ldarg: Arg(il.ReadUInt16()); break;
                case >= Ldnull and <= Ldc_i4_8: steps.Add(Step.Other); break;
                case Ldc_i4_s: il.ReadByte(); steps.Add(Step.Other); break;
                case Ldc_i4 or Ldc_r4: il.ReadInt32(); steps.Add(Step.Other); break;
                case Ldc_i8 or Ldc_r8: il.ReadInt64(); steps.Add(Step.Other); break;
                case Ldfld or Stfld or Ldsfld or Stsfld:
                    bool shared = op is Ldsfld or Stsfld, write = op is Stfld or Stsfld;
                    if (!StorageOracle.OwnField(md, owner, il, shared, write) ||
                        !shared && !FromReceiver(steps, write ? 1 : 0)) return null;
                    return new Hit(op, offset, il.ReadInt32());
                default: return null;
            }
        }
        return null;

        void Arg(int i) => steps.Add(instance && i == 0 ? Step.Receiver : Step.Other);
    }

    // A backwards demand for just one operand, counted from the stack top.
    // Under the valid-IL assumption stack heights and stored values are typed.
    private static bool FromReceiver(List<Step> steps, int depth)
    {
        for (int i = steps.Count - 1; i >= 0; --i)
            switch (steps[i])
            {
                case Step.Drop: depth++; break;
                case Step.Copy: depth = Math.Max(0, depth - 1); break;
                default:
                    if (depth == 0) return steps[i] == Step.Receiver;
                    depth--;
                    break;
            }
        return false;
    }

    private static void CheckExamples()
    {
        if (!FromReceiver([Step.Receiver, Step.Other, Step.Drop, Step.Copy], 1) ||
            FromReceiver([Step.Other, Step.Receiver, Step.Drop], 0) ||
            FromReceiver([Step.Other, Step.Receiver], 1))
            throw new InvalidDataException("Check the field receiver below the assigned value");

        var bytes = StorageInputs.Emit("""
            class C {
                C next;
                static int n;
                public C Own() => next;
                public void Other() { ((C)null).next = this; }
                public static C Argument(C c) => c.next;
                public int More() => n = 5;
                public void Before() { try { next = this; throw null; } catch { } }
                public int After(int d) { try { return 1 / d; } finally { n = d; } }
                public C Guard(bool b) => b ? next : this;
                public C Through() => Own().next;
                public void Set(int x) { n = 123456789; }
            }
            abstract class A { protected int v; public int Base() => v; }
            class B : A { public int Inherited() => v; }
            struct S { int i; public int Cell() => i; }
            """, OptimizationLevel.Release);
        using var pe = new PEReader(new MemoryStream(bytes));
        var md = pe.GetMetadataReader();
        var choices = StorageReceivers.Index(md);
        Hit? At(string name)
        {
            var method = md.GetMethodDefinition(md.MethodDefinitions.Single(h =>
                md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name)));
            var hit = Inspect(pe, md, method, choices, out var rule, out int receiver, out bool eh);
            if (name == "Before" && !eh ||
                name == "Base" && (rule != "derived" ||
                    receiver != MetadataTokens.GetToken(md.TypeDefinitions.Single(h =>
                        md.StringComparer.Equals(md.GetTypeDefinition(h).Name, "B"))) ||
                    hit?.Field != MetadataTokens.GetToken(md.FieldDefinitions.Single(h =>
                        md.StringComparer.Equals(md.GetFieldDefinition(h).Name, "v")))))
                throw new InvalidDataException("Check region, receiver and accessed field identity");
            return hit;
        }
        if (At("Own")?.Operation != Ldfld || At("More")?.Operation != Stsfld ||
            At("Before")?.Operation != Stfld || At("Set") is not { Offset: 5, Operation: Stsfld } ||
            At("Base")?.Operation != Ldfld || At("Cell")?.Operation != Ldfld)
            throw new InvalidDataException("Check field evidence on ordinary, derived and value-type inputs");
        foreach (var name in new[] { "Other", "Argument", "After", "Guard", "Through", "Inherited" })
            if (At(name) != null) throw new InvalidDataException("Invalid field evidence for " + name);
    }
}
