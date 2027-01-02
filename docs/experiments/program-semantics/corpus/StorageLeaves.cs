using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;

// Independent reference rule for non-leaves only. No call graph or verdict
// from the analyzer. Input existence is checked separately before counting.
internal static class StorageLeaves
{
    private readonly record struct Label(bool Read, bool Write, bool Instantiated);

    internal static void Report(IEnumerable<(string Group, string Name, byte[] Bytes)> images)
    {
        CheckExamples();
        Console.WriteLine("group\timage\ttoken\tread\twrite\tinstantiated\tdefinitions");
        foreach (var (group, name, bytes) in images)
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var md = pe.GetMetadataReader();
            StorageCalibration.CheckImplementation(md, name);
            foreach (int token in StorageDemandScope.Select(md))
            {
                var label = Inspect(pe, md, (MethodDefinitionHandle)MetadataTokens.EntityHandle(token), out var definitions);
                Console.WriteLine($"{group}\t{name}\t{token:X8}\t{Mark(label.Read)}\t{Mark(label.Write)}" +
                    $"\t{(label.Instantiated ? 1 : 0)}\t{definitions}");
            }
        }
        static char Mark(bool value) => value ? 'T' : '?';
    }

    private static Label Inspect(PEReader pe, MetadataReader md, MethodDefinitionHandle entry, out string definitions)
    {
        definitions = "";
        SortedSet<int>? targets = null;
        if (Body(entry) is not { } root) return default;
        bool read = true, write = true;
        var own = StorageOracle.Exclude(root.GetILReader(), out _, true, Visit);
        if (!own.Calls || !(own.NoRead && read || own.NoWrite && write)) return default;
        if (targets != null) definitions = string.Join(",", targets.Select(t => t.ToString("X8")));
        return new(own.NoRead && read, own.NoWrite && write, targets != null);

        MethodBodyBlock? Body(MethodDefinitionHandle h)
        {
            var m = md.GetMethodDefinition(h);
            const MethodImplAttributes allowed = MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization |
                MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization;
            if (m.RelativeVirtualAddress == 0 || (m.ImplAttributes & ~allowed) != 0 ||
                (m.Attributes & (MethodAttributes.Abstract | MethodAttributes.PinvokeImpl |
                    MethodAttributes.RTSpecialName)) != 0)
                return null;
            var b = pe.GetMethodBody(m.RelativeVirtualAddress);
            return b.ExceptionRegions.IsEmpty && b.GetILReader().Length > 0 ? b : null;
        }

        void Visit(ILOpCode op, int token)
        {
            if (!read && !write) return;
            if (op == ILOpCode.Newobj) { read = write = false; return; }
            var h = MetadataTokens.EntityHandle(token);
            bool generic = h.Kind == HandleKind.MethodSpecification;
            var spec = generic ? md.GetMethodSpecification((MethodSpecificationHandle)h) : default;
            if (generic) h = spec.Method;
            if (h.Kind != HandleKind.MethodDefinition || h.IsNil) { read = write = false; return; }
            var target = (MethodDefinitionHandle)h;
            var m = md.GetMethodDefinition(target);
            var caller = md.GetMethodDefinition(entry);
            if (m.GetDeclaringType() != caller.GetDeclaringType() &&
                    md.GetTypeDefinition(m.GetDeclaringType()).GetGenericParameters().Count != 0 ||
                (m.GetGenericParameters().Count > 0) != generic ||
                generic && !StorageEntries.ClosedArguments(md, caller, spec, m) ||
                op == ILOpCode.Callvirt && (m.Attributes & (MethodAttributes.Static | MethodAttributes.Virtual)) != 0 ||
                Body(target) is not { } child)
            {
                read = write = false;
                return;
            }
            if (generic) (targets ??= []).Add(MetadataTokens.GetToken(target));

            // Under the trusted binding, the chosen MethodDef's entire body
            // excludes the operation for any legal substitution and arguments.
            // No conclusion from a child with calls or an unrecognized opcode.
            var absent = StorageOracle.Exclude(child.GetILReader(), out _, true);
            read &= absent.NoRead && !absent.Calls;
            write &= absent.NoWrite && !absent.Calls;
        }
    }

    private static void CheckExamples()
    {
        var bytes = StorageInputs.Emit("""
            class Example
            {
                static int n;
                static T Id<T>(T x) => x;
                static int Field<T>() => n;
                static int GenericRead() => Field<int>();
                static T Forward<T>(T x) => Id(x);
                static int Leaf(int x) => x;
                int Plain() => 7;
                public virtual int Dynamic() => 7;
                static int Store() { n = 1; return 0; }
                static int Load() => n;
                static int Either(bool b) => b ? Id(1) : Leaf(0);
                static int One(Example x) => x.Plain();
                static int Open(Example x) => x.Dynamic();
                static int Side(bool b) => b ? Leaf(0) : Store();
                static int Both(bool b) => b ? Load() : Store();
                static int Chain() => Side(false);
                static int Missing(bool b) => b ? Leaf(0) : System.Math.Abs(-1);
                static int Earlier() { n = 7; return Leaf(0); }
                static int Later() { int v = Leaf(0); n = v; return v; }
                static int Recur(int n) => n < 0 ? Recur(n + 1) : 0;
                static object Allocate() => new object();
                static int Handler(int n) { try { return Leaf(n); } catch { return 0; } }
                static int Throws() { n = 1; throw null; }
                static int Exceptional() => Throws();
            }
            class Derived : Example
            {
                public override int Dynamic() => System.Math.Abs(-1);
                public int Parent() => base.Dynamic();
            }
            """, OptimizationLevel.Release);
        using var pe = new PEReader(new MemoryStream(bytes, writable: false));
        var md = pe.GetMetadataReader();
        Label At(string name) => Inspect(pe, md, md.MethodDefinitions.Single(h =>
            md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name)), out _);
        if (At("Either") != new Label(true, true, true) || At("One") != new Label(true, true, false) ||
            At("GenericRead") != new Label(false, true, true) || At("Forward") != new Label(true, true, true) ||
            At("Parent") != new Label(true, true, false))
            throw new InvalidDataException("Check type arguments and non-virtual instance calls");
        foreach (var name in new[] { "Side", "Earlier", "Later", "Exceptional" })
            if (At(name) != new Label(true, false, false))
                throw new InvalidDataException($"Check caller and callee writes at {name}");
        foreach (var name in new[] { "Leaf", "Open", "Both", "Chain", "Missing", "Recur", "Allocate", "Handler" })
            if (At(name) != default) throw new InvalidDataException($"Check overlapping or unresolved paths at {name}");
    }
}
