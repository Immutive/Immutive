using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;

// Add absence labels without observing any answer from the analyzer. Direct
// entry to trusted verifiable IL under the same initialized environment as D1.
// Nonemptiness and exclusion over *all* inputs are separate obligations.
internal static class StorageEntries
{
    // Measure both barriers even when the direct-entry check would stop first.
    // Only the frozen cohort is compared, never use this as an admission test.
    internal static void Signatures(IEnumerable<(string Group, string Name, byte[] Bytes)> images, bool prefixes = false)
    {
        Console.WriteLine(prefixes ? "group\timage\ttoken\tstatic\tsignature\tprefix" :
            "group\timage\ttoken\towner\tgeneric\theader\tresult\targuments");
        foreach (var (group, name, bytes) in images)
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var md = pe.GetMetadataReader();
            StorageCalibration.CheckImplementation(md, name);
            foreach (int token in StorageDemandScope.Select(md))
            {
                var m = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(token));
                var t = md.GetTypeDefinition(m.GetDeclaringType());
                int types = t.GetGenericParameters().Count, methods = m.GetGenericParameters().Count;
                bool instance = (m.Attributes & MethodAttributes.Static) == 0;
                if (prefixes)
                {
                    var bytesOfIL = pe.GetMethodBody(m.RelativeVirtualAddress).GetILReader();
                    var prefix = bytesOfIL.ReadBytes(Math.Min(48, bytesOfIL.RemainingBytes));
                    Console.WriteLine($"{group}\t{name}\t{token:X8}\t{!instance}\t" +
                        $"{Convert.ToHexString(md.GetBlobBytes(m.Signature))}\t{Convert.ToHexString(prefix)}");
                    continue;
                }
                bool owner = !m.Attributes.HasFlag(MethodAttributes.SpecialName) && types == 0 && methods == 0 &&
                    t.BaseType.Kind == HandleKind.TypeReference && Receiver(md, t) == "object" &&
                    (t.Attributes & (TypeAttributes.Import | TypeAttributes.ExplicitLayout | TypeAttributes.Interface)) == 0 &&
                    !(instance && t.Attributes.HasFlag(TypeAttributes.Abstract));
                var sig = md.GetBlobReader(m.Signature);
                var header = sig.ReadSignatureHeader();
                if (header.IsGeneric) sig.ReadCompressedInteger();
                int n = sig.ReadCompressedInteger();
                var check = sig;
                bool result = StorageOracle.SimpleType(ref check, true, out _);
                // Advance over the complete return type, including nested
                // signatures, regardless of what the narrow test accepted.
                var decoder = new SignatureDecoder<bool, Limits>(Values.Instance, md, new(types, methods));
                decoder.DecodeType(ref sig, allowTypeSpecifications: true);
                bool args = true;
                for (int i = 0; i < n && args; i++)
                    args = StorageOracle.SimpleType(ref sig, false, out _);
                Console.WriteLine($"{group}\t{name}\t{token:X8}\t{owner}\t{types + methods > 0}" +
                    $"\t{header.RawValue == (instance ? 0x20 : 0)}\t{result}\t{args && sig.RemainingBytes == 0}");
            }
        }
    }

    internal static void Report(IEnumerable<(string Group, string Name, byte[] Bytes)> images)
    {
        CheckExamples();
        Console.WriteLine("group\timage\ttoken\tentry\tread\twrite\tbody-read\tbody-write\tunsupported" +
            "\tmore-read\tmore-write\tmore-body-read\tmore-body-write\tnext" +
            "\treceiver\treceiver-rule\tderived-read\tderived-write\tderived-body-read\tderived-body-write\tblocked");
        foreach (var (group, name, bytes) in images)
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var md = pe.GetMetadataReader();
            StorageCalibration.CheckImplementation(md, name);
            var choices = StorageReceivers.Index(md);
            foreach (int token in StorageDemandScope.Select(md))
            {
                var entry = (MethodDefinitionHandle)MetadataTokens.EntityHandle(token);
                var t = Label(pe, md, entry, out var unsupported);
                ILOpCode? next = null;
                StorageTruth extra = default;
                if (unsupported is ILOpCode.Ldarga_s or ILOpCode.Ldloca_s or ILOpCode.Ldarga or ILOpCode.Ldloca)
                {
                    var il = pe.GetMethodBody(md.GetMethodDefinition(entry).RelativeVirtualAddress).GetILReader();
                    extra = Absent(il, t.Rule, out next, localAddresses: true);
                }
                int receiver = 0;
                StorageTruth derived = default;
                ILOpCode? blocked = null;
                if (t.Rule == "abstract" && choices.TryGetValue(md.GetMethodDefinition(entry).GetDeclaringType(), out var concrete))
                {
                    receiver = MetadataTokens.GetToken(concrete);
                    derived = Label(pe, md, entry, out blocked, concrete);
                }
                Console.WriteLine($"{group}\t{name}\t{token:X8}\t{t.Rule}\t{Mark(t.Read)}\t{Mark(t.Write)}" +
                    $"\t{Mark(t.BodyRead)}\t{Mark(t.BodyWrite)}\t{unsupported}" +
                    $"\t{Mark(extra.Read)}\t{Mark(extra.Write)}\t{Mark(extra.BodyRead)}\t{Mark(extra.BodyWrite)}\t{next}" +
                    $"\t{receiver:X8}\t{derived.Rule}\t{Mark(derived.Read)}\t{Mark(derived.Write)}" +
                    $"\t{Mark(derived.BodyRead)}\t{Mark(derived.BodyWrite)}\t{blocked}");
            }
        }
        static char Mark(bool? value) => value == true ? 'T' : '?';
    }

    private static StorageTruth Label(PEReader pe, MetadataReader md, MethodDefinitionHandle handle,
        out ILOpCode? unsupported, TypeDefinitionHandle concrete = default)
    {
        unsupported = null;
        if (StorageOracle.Label(pe, md, handle).Rule != "input-unknown")
            return new(null, null, null, null, "retained");
        var method = md.GetMethodDefinition(handle);
        var (admitted, rule) = Input(md, method, concrete);
        if (!admitted) return new(null, null, null, null, rule);
        var body = pe.GetMethodBody(method.RelativeVirtualAddress);
        return Absent(body.GetILReader(), "entry-" + rule, out unsupported, localAddresses: !concrete.IsNil);
    }

    // Admissibility is independent of the instruction decoder and the
    // property being checked. This does not establish application reachability.
    internal static (bool Admitted, string Rule) Input(MetadataReader md, MethodDefinition method,
        TypeDefinitionHandle concrete = default)
    {
        var owner = md.GetTypeDefinition(method.GetDeclaringType());
        var types = owner.GetGenericParameters();
        var methods = method.GetGenericParameters();
        if (!CanClose(md, types) || !CanClose(md, methods)) return (false, "constraint");
        if ((owner.Attributes & (TypeAttributes.Import | TypeAttributes.Interface | TypeAttributes.ExplicitLayout)) != 0)
            return (false, "owner");

        bool instance = !method.Attributes.HasFlag(MethodAttributes.Static);
        string rule = "static";
        if (!concrete.IsNil)
        {
            if (!instance || !owner.Attributes.HasFlag(TypeAttributes.Abstract) ||
                !StorageReceivers.Reaches(md, concrete, method.GetDeclaringType()))
                throw new InvalidDataException("Wrong concrete receiver for the specified direct entry");
            rule = "derived";
        }
        else if (instance)
        {
            if (owner.Attributes.HasFlag(TypeAttributes.Abstract)) return (false, "abstract");
            rule = Receiver(md, owner);
            if (rule == "base") return (false, rule);
        }

        var reader = md.GetBlobReader(method.Signature);
        var decoder = new SignatureDecoder<bool, Limits>(Values.Instance, md, new(types.Count, methods.Count));
        var sig = decoder.DecodeMethodSignature(ref reader);
        if (reader.RemainingBytes != 0 || sig.Header.RawValue != ((instance ? 0x20 : 0) | (methods.Count > 0 ? 0x10 : 0)) ||
            sig.GenericParameterCount != methods.Count || !sig.ReturnType || !sig.ParameterTypes.All(x => x))
            return (false, "signature");
        return (true, rule);
    }

    private static StorageTruth Absent(BlobReader il, string rule, out ILOpCode? unsupported, bool localAddresses)
    {
        var (read, write, calls) = StorageOracle.Exclude(il, out unsupported, localAddresses);
        bool? r = read ? true : null, w = write ? true : null;
        return new(calls ? null : r, calls ? null : w, r, w, rule);
    }

    // Choose System.Object for each unconstrained, class or new() parameter.
    // Require a witness even for unused parameters and enclosing generic types.
    private static bool CanClose(MetadataReader md, GenericParameterHandleCollection parameters)
    {
        foreach (var handle in parameters)
        {
            var p = md.GetGenericParameter(handle);
            if (p.GetConstraints().Count != 0 || (p.Attributes & ~(GenericParameterAttributes.ReferenceTypeConstraint |
                GenericParameterAttributes.DefaultConstructorConstraint)) != 0)
                return false;
        }
        return true;
    }

    // Only ordinary concrete classes with a known local chain to Object,
    // or a value type (managed pointer to an initialized typed local).
    internal static string Receiver(MetadataReader md, TypeDefinition owner)
    {
        var parent = owner.BaseType;
        bool direct = true;
        int remaining = md.TypeDefinitions.Count;
        while (parent.Kind == HandleKind.TypeDefinition && !parent.IsNil)
        {
            if (--remaining < 0) throw new InvalidDataException("Cyclic base classes");
            var local = md.GetTypeDefinition((TypeDefinitionHandle)parent);
            if ((local.Attributes & (TypeAttributes.Import | TypeAttributes.Interface | TypeAttributes.ExplicitLayout)) != 0)
                return "base";
            parent = local.BaseType;
            direct = false;
        }
        if (parent.Kind != HandleKind.TypeReference) return "base";
        var t = md.GetTypeReference((TypeReferenceHandle)parent);
        if (t.ResolutionScope.Kind != HandleKind.AssemblyReference || !md.StringComparer.Equals(t.Namespace, "System"))
            return "base";
        var a = md.GetAssemblyReference((AssemblyReferenceHandle)t.ResolutionScope);
        if ((md.GetString(a.Name), Convert.ToHexStringLower(md.GetBlobBytes(a.PublicKeyOrToken))) is not
            (("mscorlib", "b77a5c561934e089") or ("System.Runtime", "b03f5f7f11d50a3a") or
             ("System.Private.CoreLib", "7cec85d7bea7798e"))) return "base";
        if (md.StringComparer.Equals(t.Name, "Object")) return "object";
        return direct && md.StringComparer.Equals(t.Name, "ValueType") ? "cell" : "base";
    }

    private readonly record struct Limits(int Types, int Methods);

    // The corpus is trusted to have valid instantiations, including constraints.
    // Check arity, signature form and the scope of type/method variables here.
    internal static bool ClosedArguments(MetadataReader md, MethodDefinition caller,
        MethodSpecification instance, MethodDefinition callee)
    {
        var context = new Limits(md.GetTypeDefinition(caller.GetDeclaringType()).GetGenericParameters().Count,
            caller.GetGenericParameters().Count);
        var decoder = new SignatureDecoder<bool, Limits>(Values.Instance, md, context);
        var signature = md.GetBlobReader(instance.Signature);
        var args = decoder.DecodeMethodSpecificationSignature(ref signature);
        return args.Length > 0 && args.Length == callee.GetGenericParameters().Count &&
            signature.RemainingBytes == 0 && args.All(x => x);
    }

    // A valid, closed compiler signature admits null references (including
    // arrays), zero-initialized values and a distinct typed local per byref.
    // External definitions must already bind. The signature after substitution
    // must be valid, including the constraints of constructed types.
    private sealed class Values : ISignatureTypeProvider<bool, Limits>
    {
        internal static readonly Values Instance = new();
        public bool GetPrimitiveType(PrimitiveTypeCode code) => code != PrimitiveTypeCode.TypedReference;
        public bool GetTypeFromDefinition(MetadataReader md, TypeDefinitionHandle handle, byte kind) =>
            !handle.IsNil && kind is 0x11 or 0x12;
        public bool GetTypeFromReference(MetadataReader md, TypeReferenceHandle handle, byte kind) =>
            !handle.IsNil && kind is 0x11 or 0x12;
        public bool GetGenericInstantiation(bool generic, ImmutableArray<bool> args) => generic && args.All(x => x);
        public bool GetGenericMethodParameter(Limits c, int i) => (uint)i < (uint)c.Methods;
        public bool GetGenericTypeParameter(Limits c, int i) => (uint)i < (uint)c.Types;
        public bool GetSZArrayType(bool item) => item;
        public bool GetArrayType(bool item, ArrayShape shape) => item;
        public bool GetByReferenceType(bool item) => item;
        public bool GetFunctionPointerType(MethodSignature<bool> signature) => false;
        public bool GetModifiedType(bool modifier, bool type, bool required) => false;
        public bool GetPinnedType(bool item) => false;
        public bool GetPointerType(bool item) => false;
        public bool GetTypeFromSpecification(MetadataReader md, Limits context, TypeSpecificationHandle handle, byte kind) => false;
    }

    private static void CheckExamples()
    {
        // Small decoder inputs, not complete methods. Include operand bytes
        // that would look like a call or an access if decoded out of alignment.
        static StorageTruth Decode(byte[] code)
        {
            using var buffer = new PEReader(ImmutableArray.CreateRange(code));
            return Absent(buffer.GetEntireImage().GetReader(), "test", out _, true);
        }
        if (Decode([0x0f, 0x28, 0x26, 0x2a]) is not { Read: true, Write: true } ||
            Decode([0xfe, 0x0d, 0x7b, 0x00, 0x26, 0x2a]) is not { Read: true, Write: true } ||
            Decode([0xfe, 0x0a, 0, 0, 0x4a, 0x2a]) is not { BodyRead: null, BodyWrite: true } ||
            Decode([0x12, 0, 0x16, 0x54, 0x2a]) is not { BodyRead: true, BodyWrite: null } ||
            Decode([0x0f, 0, 0x28, 1, 0, 0, 6, 0x2a]) is not { Read: null, Write: null, BodyWrite: true } ||
            Decode([0x12, 0, 0x7c, 1, 0, 0, 4]) is not { BodyRead: null, BodyWrite: null })
            throw new InvalidDataException("Check address widths, unresolved instructions and indirect uses");

        var bytes = StorageInputs.Emit("""
            abstract class A {
                protected static int n;
                public static int S(ref int i) => 0;
                public virtual int F() => 0;
                public object Pack(int value) => value;
                public void Transfer() { F(); n = 1; }
                public void Fail() { n = 1; throw null; }
            }
            abstract class Middle : A { }
            sealed class B : Middle { public int G() => 0; public override int F() => ++n; }
            abstract class Other { public int Uncovered() => 0; }
            abstract class NotConcrete : Other { }
            sealed class Generic<T> : Other { }
            struct V { public V() { throw null; } public int Value() => 0; }
            class Box<T> where T : class, new() {
                static int saved;
                public int Any<U>(T a, U b) => 0;
                public int Extern(System.IDisposable x) => System.Math.Abs(1);
                public int Load() => saved;
                public void Store() => saved = 1;
                public void Before() { saved = 1; throw null; }
                public void After(int i) { System.Math.Abs(i); saved = 1; }
                public int Handler(int i) { try { return checked(i + 1); } catch { return saved; } }
                public int Constrained<U>() where U : T => 0;
            }
            class Restricted<T> where T : struct { public static int Static() => 0; }
            static class C {
                public static int Ref(ref int i, ref string s) => 0;
                public static int Values(System.DateTime d, int? n, V v, int[,] a,
                    System.Collections.Generic.List<string[]> list) => 0;
                public static int Existing(int i) => i;
            }
            """, OptimizationLevel.Release);
        using var pe = new PEReader(new MemoryStream(bytes, writable: false));
        var md = pe.GetMetadataReader();
        TypeDefinitionHandle Type(string name) => md.TypeDefinitions.Single(h =>
            md.StringComparer.Equals(md.GetTypeDefinition(h).Name, name));
        var a = Type("A");
        var b = Type("B");
        var choices = StorageReceivers.Index(md);
        if (choices.Count != 2 || choices[a] != b || choices[Type("Middle")] != b ||
            StorageReceivers.Reaches(md, b, Type("Other")) || StorageReceivers.Reaches(md, Type("Middle"), a) ||
            StorageReceivers.Reaches(md, Type("Generic`1"), Type("Other")))
            throw new InvalidDataException("Check concrete paths, abstract intermediates and open type parameters");

        StorageTruth At(string name, bool derived = false) => Label(pe, md, md.MethodDefinitions.Single(h =>
            md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name) &&
            (name != "F" || md.GetMethodDefinition(h).GetDeclaringType() == a)), out _, derived ? b : default);
        if (At("F", true) is not { Read: true, Write: true, BodyRead: true, BodyWrite: true } ||
            At("Pack", true) is not { Rule: "entry-derived", Read: null, Write: null, BodyRead: null, BodyWrite: null } ||
            At("Transfer", true) is not { Read: null, Write: null, BodyRead: true, BodyWrite: null } ||
            At("Fail", true) is not { Read: true, Write: null, BodyRead: true, BodyWrite: null } ||
            At("Uncovered").Rule != "abstract")
            throw new InvalidDataException("Check the declared body independently of dispatch");
        foreach (var name in new[] { "S", "G", "Value", "Any", "Ref", "Values" })
            if (At(name) is not { Read: true, Write: true, BodyRead: true, BodyWrite: true })
                throw new InvalidDataException($"Check direct entry {name} {At(name)}");
        if (At("F").Rule != "abstract" || At("Value").Rule != "entry-cell" ||
            At("Static").Rule != "constraint" || At("Constrained").Rule != "constraint" ||
            At("Existing").Rule != "retained" || At("Handler").Rule != "retained" ||
            At("Before") is not { Read: true, Write: null, BodyRead: true, BodyWrite: null } ||
            At("After") is not { Read: null, Write: null, BodyRead: true, BodyWrite: null } ||
            At("Extern") is not { Read: null, Write: null, BodyRead: true, BodyWrite: true } ||
            At("Load") is not { Read: null, Write: true, BodyRead: null, BodyWrite: true } ||
            At("Store") is not { Read: true, Write: null, BodyRead: true, BodyWrite: null })
            throw new InvalidDataException("Check generic, receiver and transfer boundaries");
    }
}
