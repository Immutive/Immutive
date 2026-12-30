using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

// A closed experiment on valid, trusted compiler outputs. Never use an IL
// observation as a verdict on the assembly that a consumer will actually run.
internal static class ExternalBody
{
    private enum Result { WithinSubset, Initializer, ModuleInitializer, Unsupported, Version, Reference, Limit }

    public static void Check()
    {
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        const string clean = "text == \"yes\" ? SyntaxKind.Keyword : SyntaxKind.None";
        const string state = "public static int State;";
        const string clock = "(SyntaxKind)System.Environment.TickCount";
        int checks = 0;
        Test(clean, Result.WithinSubset);
        Test("(SyntaxKind)text.Length", Result.WithinSubset);
        Test("(SyntaxKind)text[0]", Result.WithinSubset);
        Test(clock, Result.Unsupported);
        Test($"text == \"yes\" ? SyntaxKind.Keyword : {clock}", Result.Unsupported);
        Test("(SyntaxKind)State", Result.Unsupported, state);
        Test("Read()", Result.Unsupported, $"static SyntaxKind Read() => {clock};");
        Test(clean, Result.Initializer, state + "static SyntaxFacts() => State = System.Environment.TickCount;");
        Test(clean, Result.Initializer, "public static int Stamp = System.Environment.TickCount;");
        const string slot = "static System.Collections.Generic.IEqualityComparer<int> Comparer { get; } = new Same();";
        const string helper = "sealed class Same : System.Collections.Generic.IEqualityComparer<int> { " +
            "public bool Equals(int a, int b) => a == b; public int GetHashCode(int n) => n; }";
        Test(clean, Result.WithinSubset, slot + helper);
        Test(clean, Result.Initializer, slot.Replace("get;", "get; set;") + helper);
        Test(clean, Result.Initializer, slot + helper.Replace("{ public bool",
            "{ public Same() { _ = System.Environment.TickCount; } public bool"));
        Test(clean, Result.Initializer, slot + helper.Replace("{ public bool",
            "{ static Same() { _ = System.Environment.TickCount; } public bool"));
        Test(clean, Result.Unsupported,
            "[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]");
        Test(clean, Result.ModuleInitializer, state +
            "[System.Runtime.CompilerServices.ModuleInitializer] internal static void Start() => State++;");
        Test(clean, Result.Reference, reference: true);
        Test(clean, Result.Version, major: 2);
        Test(clock, Result.Unsupported, major: 2, expectedMajor: 2);
        Test("SyntaxKind.None", Result.WithinSubset, budget: 2);
        Test("SyntaxKind.None", Result.Limit, budget: 1);
        Test(clean, Result.WithinSubset);
        Console.WriteLine($"PASS External IL controls={checks}");

        void Test(string expression, Result expected, string extra = "", bool reference = false,
            int major = 1, int expectedMajor = 1, int budget = 4096)
        {
            string source = $$"""
                [assembly: System.Reflection.AssemblyVersion("{{major}}.0.0.0")]
                namespace Probe;
                public enum SyntaxKind { None, Keyword }
                public static class SyntaxFacts
                {
                    {{extra}}
                    public static SyntaxKind GetKeywordKind(string text) => {{expression}};
                }
                """;
            using var image = new MemoryStream();
            var build = CSharpCompilation.Create("Probe", [CSharpSyntaxTree.ParseText(source)], [core],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
            var output = build.Emit(image, options: reference
                ? new EmitOptions(metadataOnly: true, includePrivateMembers: false) : null);
            if (!output.Success) throw new InvalidOperationException(string.Join("\n", output.Diagnostics));
            image.Position = 0;
            var actual = Inspect(image, "Probe", new Version(expectedMajor, 0, 0, 0), budget);
            if (actual != expected) throw new InvalidOperationException($"Expected {expected}, got {actual} for {source}");
            checks++;
        }
    }

    public static void CheckSdk()
    {
        using var image = File.OpenRead(typeof(SyntaxFacts).Assembly.Location);
        var actual = Inspect(image, "Microsoft.CodeAnalysis.CSharp", new Version(5, 12, 0, 0), 4096);
        if (actual != Result.WithinSubset) throw new InvalidOperationException($"SDK keyword lookup changed: {actual}");
        Console.WriteLine("PASS External IL keywordBody=within-subset keywordType=within-subset");
    }

    private static Result Inspect(Stream image, string name, Version version, int budget)
    {
        using var pe = new PEReader(image);
        var md = pe.GetMetadataReader();
        var assembly = md.GetAssemblyDefinition();
        if (assembly.Version != version || !md.StringComparer.Equals(assembly.Name, name)) return Result.Version;
        foreach (var attr in assembly.GetCustomAttributes())
        {
            var ctor = md.GetCustomAttribute(attr).Constructor;
            if (ctor.Kind == HandleKind.MemberReference &&
                md.GetMemberReference((MemberReferenceHandle)ctor).Parent is { Kind: HandleKind.TypeReference } parent &&
                md.StringComparer.Equals(md.GetTypeReference((TypeReferenceHandle)parent).Name, "ReferenceAssemblyAttribute"))
                return Result.Reference;
        }

        TypeDefinitionHandle Type(string typeName) => md.TypeDefinitions.Single(h =>
            md.StringComparer.Equals(md.GetTypeDefinition(h).Name, typeName) &&
            md.StringComparer.Equals(md.GetTypeDefinition(h).Namespace, name));
        bool Initializer(TypeDefinition type) => type.GetMethods().Any(h =>
            md.StringComparer.Equals(md.GetMethodDefinition(h).Name, ".cctor"));
        var owner = md.GetTypeDefinition(Type("SyntaxFacts"));
        var method = md.GetMethodDefinition(owner.GetMethods().Single(h =>
            md.StringComparer.Equals(md.GetMethodDefinition(h).Name, "GetKeywordKind")));
        var sig = md.GetBlobReader(method.Signature);
        if (method.RelativeVirtualAddress == 0) return Result.Reference;
        if (!owner.Attributes.HasFlag(TypeAttributes.Abstract | TypeAttributes.Sealed) ||
            owner.GetGenericParameters().Count != 0 ||
            method.Attributes != (MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig) ||
            method.ImplAttributes != MethodImplAttributes.IL || sig.ReadSignatureHeader().RawValue != 0 ||
            sig.ReadCompressedInteger() != 1 || sig.ReadByte() != (byte)SignatureTypeKind.ValueType ||
            sig.ReadTypeHandle() != Type("SyntaxKind") || sig.ReadSignatureTypeCode() != SignatureTypeCode.String ||
            sig.RemainingBytes != 0) return Result.Unsupported;
        var body = pe.GetMethodBody(method.RelativeVirtualAddress);
        var il = body.GetILReader();
        if (il.Length > budget) return Result.Limit;
        if (!body.ExceptionRegions.IsEmpty || !Scan(md, il)) return Result.Unsupported;
        if (Initializer(md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1))))
            return Result.ModuleInitializer;
        return LeafBody.SafeInitializer(pe, md, owner) ? Result.WithinSubset : Result.Initializer;
    }

    // Inspect every branch, including unreachable calls. The input is valid
    // compiler IL. Stack safety and termination are outside this experiment.
    private static bool Scan(MetadataReader md, BlobReader il)
    {
        while (il.RemainingBytes > 0)
        {
            var op = (ILOpCode)il.ReadByte();
            if (op.IsBranch()) { il.Offset += op.GetBranchOperandSize(); continue; }
            switch (op)
            {
                case ILOpCode.Ldarg_0 or ILOpCode.Ldloc_0 or ILOpCode.Ldloc_1 or ILOpCode.Stloc_0 or ILOpCode.Stloc_1 or
                    >= ILOpCode.Ldc_i4_m1 and <= ILOpCode.Ldc_i4_8 or ILOpCode.Sub or ILOpCode.Ret:
                    break;
                case ILOpCode.Ldc_i4_s:
                    il.ReadByte();
                    break;
                case ILOpCode.Ldstr or ILOpCode.Ldc_i4:
                    il.ReadInt32();
                    break;
                case ILOpCode.Switch:
                    var count = il.ReadInt32();
                    if ((uint)count > il.RemainingBytes / 4) return false;
                    il.Offset += count * 4;
                    break;
                case ILOpCode.Call or ILOpCode.Callvirt:
                    if (!StringOperation(md, MetadataTokens.EntityHandle(il.ReadInt32()))) return false;
                    break;
                default:
                    return false;
            }
        }
        return true;
    }

    private static bool StringOperation(MetadataReader md, EntityHandle handle)
    {
        if (handle.Kind != HandleKind.MemberReference) return false;
        var member = md.GetMemberReference((MemberReferenceHandle)handle);
        if (member.Parent.Kind != HandleKind.TypeReference) return false;
        var type = md.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (!md.StringComparer.Equals(type.Name, "String") || !md.StringComparer.Equals(type.Namespace, "System") ||
            type.ResolutionScope.Kind != HandleKind.AssemblyReference) return false;
        var assembly = md.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope);
        var token = Convert.ToHexString(md.GetBlobBytes(assembly.PublicKeyOrToken));
        if ((md.GetString(assembly.Name), token, assembly.Version.ToString()) is not
            (("System.Runtime", "B03F5F7F11D50A3A", "10.0.0.0") or
             ("System.Private.CoreLib", "7CEC85D7BEA7798E", "11.0.0.0"))) return false;
        // Exact CLI signatures for the instance accessors and static string comparison.
        return (md.GetString(member.Name), Convert.ToHexString(md.GetBlobBytes(member.Signature))) is
            ("get_Length", "200008") or ("get_Chars", "20010308") or ("op_Equality", "0002020E0E");
    }
}
