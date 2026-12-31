using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Offline observations of direct instructions in a trusted installed runtime.
// Never load a target assembly or use these rows to grant an analyzer contract.
// JIT intrinsics, native images, callees and reachability are outside this scan.
internal static class RuntimeEvidence
{
    public static void Write(string runtimeDirectory, string outputPath)
    {
        var root = new DirectoryInfo(runtimeDirectory);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root.FullName, "Microsoft.NETCore.App.deps.json")));
        var deps = manifest.RootElement;
        var target = deps.GetProperty("runtimeTarget").GetProperty("name").GetString()!;
        var version = Version.Parse(root.Name);
        if (version.Major is not (10 or 11) || !target.StartsWith($".NETCoreApp,Version=v{version.ToString(2)}/", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a .NET 10 or 11 shared runtime");
        var runtime = deps.GetProperty("targets").GetProperty(target)
            .GetProperty($"Microsoft.NETCore.App.Runtime.{target.Split('/')[1]}/{root.Name}").GetProperty("runtime");
        var files = runtime.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
        if (!files.Contains("System.Private.CoreLib.dll") ||
            files.Any(name => Path.GetFileName(name) != name || !name.EndsWith(".dll", StringComparison.Ordinal)))
            throw new InvalidDataException("Invalid runtime manifest");

        // Hash, symbols, tokens and bodies all come from the same snapshot.
        var images = files.Select(name => ImmutableArray.CreateRange(File.ReadAllBytes(Path.Combine(root.FullName, name)))).ToArray();
        var references = images.Select(image => MetadataReference.CreateFromImage(image)).ToArray();
        var compilation = CSharpCompilation.Create("RuntimeInventory", references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var rows = new List<string>();
        // Keep positive and negative controls on the reviewed runtime versions.
        var checks = new Dictionary<string, (string Body, Evidence Expected)>(StringComparer.Ordinal)
        {
            ["M:System.Math.Sign(System.Int32)"] = ("IntegerLeafIL", Evidence.None),
            ["M:System.Math.Sign(System.Double)"] = ("ObservedIL", Evidence.Throw),
            ["M:System.Collections.Generic.List`1.Add(`0)"] = ("ObservedIL", Evidence.InstanceWrite),
            ["P:System.String.Length"] = ("ObservedIL", Evidence.InstanceRead),
            ["P:System.Type.Namespace"] = ("Abstract", Evidence.None),
            ["M:System.OperatingSystem.IsLinux"] = ("ObservedIL", Evidence.None),
            ["M:System.Random.Next"] = ("ObservedIL", Evidence.IndirectCall)
        };
        int leaves = 0;
        for (int i = 0; i < files.Length; i++)
        {
            using var pe = new PEReader(images[i]);
            var md = pe.GetMetadataReader();
            if (compilation.GetAssemblyOrModuleSymbol(references[i]) is not IAssemblySymbol assembly ||
                !md.IsAssembly || md.AssemblyFiles.Count != 0 || files[i] != assembly.Name + ".dll" ||
                assembly.Identity.Version.ToString() != runtime.GetProperty(files[i]).GetProperty("assemblyVersion").GetString() ||
                assembly.GetAttributes().Any(a => a.AttributeClass?.Name == "ReferenceAssemblyAttribute"))
                throw new InvalidDataException("Expected a runtime implementation in " + files[i]);
            string hash = Convert.ToHexStringLower(SHA256.HashData(images[i].AsSpan()));
            var initializers = md.MethodDefinitions.Select(md.GetMethodDefinition)
                .Where(m => md.StringComparer.Equals(m.Name, ".cctor")).Select(m => m.GetDeclaringType()).ToHashSet();
            bool moduleInitializer = initializers.Contains(MetadataTokens.TypeDefinitionHandle(1));
            foreach (var method in PublicMethods(assembly.GlobalNamespace))
            {
                var handle = (MethodDefinitionHandle)MetadataTokens.EntityHandle(method.MetadataToken);
                var definition = md.GetMethodDefinition(handle);
                var id = method.GetDocumentationCommentId() ?? throw new InvalidDataException(method.ToString());
                var member = method.AssociatedSymbol?.GetDocumentationCommentId() ?? id;
                var (status, evidence) = InspectMethod(pe, method, definition,
                    moduleInitializer || initializers.Contains(definition.GetDeclaringType()));
                if (status == "IntegerLeafIL") leaves++;
                if (checks.Remove(member, out var check) &&
                    (status != check.Body || (evidence & check.Expected) != check.Expected))
                    throw new InvalidDataException($"Review IL for {member}: {status} {evidence}");
                rows.Add(string.Join('\t', root.Name, target, assembly.Name, assembly.Identity.Version, hash,
                    method.MetadataToken.ToString("X8"), id, member, method.MethodKind, status,
                    evidence == Evidence.None ? "-" : evidence.ToString().Replace(", ", "|")));
            }
        }
        if (checks.Count > 0) throw new InvalidDataException("Missing runtime methods: " + string.Join(", ", checks.Keys));
        using var output = new StreamWriter(new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write)) { NewLine = "\n" };
        output.WriteLine("Runtime\tTarget\tAssembly\tVersion\tSHA256\tToken\tId\tMemberId\tMethodKind\tBody\tInstructions");
        foreach (var row in rows) output.WriteLine(row);
        Console.WriteLine($"{root.Name} {files.Length} runtime assemblies {rows.Count} public methods {leaves} integer leaf IL candidates");
    }

    private static IEnumerable<IMethodSymbol> PublicMethods(INamespaceOrTypeSymbol parent)
    {
        foreach (var symbol in parent.GetMembers())
        {
            if (symbol is INamespaceSymbol or INamedTypeSymbol { DeclaredAccessibility: Accessibility.Public })
            {
                foreach (var method in PublicMethods((INamespaceOrTypeSymbol)symbol)) yield return method;
            }
            else if (symbol is IMethodSymbol { DeclaredAccessibility: Accessibility.Public, MetadataToken: > 0 } m)
                yield return m;
        }
    }

    private static (string Status, Evidence Indicators) InspectMethod(PEReader pe, IMethodSymbol method,
        MethodDefinition definition, bool initializer)
    {
        if (definition.RelativeVirtualAddress == 0 ||
            (definition.ImplAttributes & MethodImplAttributes.CodeTypeMask) != MethodImplAttributes.IL)
            return (method.IsAbstract ? "Abstract" : "NoIL", Evidence.None);
        var body = pe.GetMethodBody(definition.RelativeVirtualAddress);
        var (evidence, integerOnly) = Inspect(body.GetILReader());
        if (!body.ExceptionRegions.IsEmpty) evidence |= Evidence.Handlers;
        if (initializer) evidence |= Evidence.Initializer;
        if ((definition.ImplAttributes & MethodImplAttributes.Synchronized) != 0) evidence |= Evidence.Synchronized;
        bool leaf = integerOnly && evidence == Evidence.None && body.LocalSignature.IsNil &&
            ScalarSignature(method) && (definition.ImplAttributes & MethodImplAttributes.InternalCall) == 0;
        return (leaf ? "IntegerLeafIL" : "ObservedIL", evidence);
    }

    private static bool ScalarSignature(IMethodSymbol method)
    {
        static bool Integer(ITypeSymbol t) => t.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or
            SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or
            SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64;
        return method.IsStatic && !method.IsGenericMethod && !method.ContainingType.IsGenericType && !method.IsVararg &&
            !method.IsVirtual && method.RefKind == RefKind.None && Integer(method.ReturnType) &&
            method.Parameters.All(p => p.RefKind == RefKind.None && Integer(p.Type));
    }

    [Flags]
    private enum Evidence
    {
        None = 0, StaticRead = 1, StaticWrite = 2, InstanceRead = 4, InstanceWrite = 8,
        IndirectRead = 16, IndirectWrite = 32, Address = 64, Call = 128, IndirectCall = 256,
        Construct = 512, Throw = 1024, Checked = 2048, Division = 4096, Handlers = 8192,
        Initializer = 16384, Synchronized = 32768, Volatile = 65536
    }

    // Read the tool's opcode definitions. Operand bytes (especially switch
    // tables and metadata tokens) must never be interpreted as instructions.
    private static readonly Dictionary<ILOpCode, OperandType> Operands = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(op => unchecked((ILOpCode)op.Value), op => op.OperandType);

    private static (Evidence Evidence, bool IntegerOnly) Inspect(BlobReader il)
    {
        var evidence = Evidence.None;
        bool integerOnly = true, loadsArgument = false;
        while (il.RemainingBytes > 0)
        {
            int code = il.ReadByte();
            if (code == 0xfe) code = 0xfe00 | il.ReadByte();
            var op = (ILOpCode)code;
            var operand = Operands[op];
            if (operand == OperandType.InlineSwitch)
            {
                int count = il.ReadInt32();
                if ((uint)count > il.RemainingBytes / 4) throw new InvalidDataException("Invalid switch table");
                il.Offset += count * 4;
                integerOnly = false;
                continue;
            }
            il.Offset += operand switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineBrTarget or OperandType.InlineField or OperandType.InlineI or OperandType.InlineMethod or
                    OperandType.InlineSig or OperandType.InlineString or OperandType.InlineTok or OperandType.InlineType or
                    OperandType.ShortInlineR => 4,
                _ => throw new InvalidDataException("Unknown operand for " + op)
            };
            evidence |= op switch
            {
                ILOpCode.Ldsfld => Evidence.StaticRead,
                ILOpCode.Stsfld => Evidence.StaticWrite,
                ILOpCode.Ldfld => Evidence.InstanceRead,
                ILOpCode.Stfld => Evidence.InstanceWrite,
                ILOpCode.Ldsflda or ILOpCode.Ldflda or ILOpCode.Ldelema or ILOpCode.Ldarga or ILOpCode.Ldarga_s => Evidence.Address,
                >= ILOpCode.Ldind_i1 and <= ILOpCode.Ldind_ref or ILOpCode.Ldobj or ILOpCode.Ldelem or ILOpCode.Ldlen or
                    >= ILOpCode.Ldelem_i1 and <= ILOpCode.Ldelem_ref => Evidence.IndirectRead,
                >= ILOpCode.Stind_ref and <= ILOpCode.Stind_r8 or ILOpCode.Stind_i or ILOpCode.Stobj or ILOpCode.Stelem or
                    >= ILOpCode.Stelem_i and <= ILOpCode.Stelem_ref or ILOpCode.Initobj or ILOpCode.Initblk => Evidence.IndirectWrite,
                ILOpCode.Cpblk or ILOpCode.Cpobj => Evidence.IndirectRead | Evidence.IndirectWrite,
                ILOpCode.Call or ILOpCode.Jmp => Evidence.Call,
                ILOpCode.Callvirt or ILOpCode.Calli => Evidence.IndirectCall,
                ILOpCode.Newobj => Evidence.Construct | Evidence.Call,
                ILOpCode.Throw or ILOpCode.Rethrow => Evidence.Throw,
                ILOpCode.Div or ILOpCode.Div_un or ILOpCode.Rem or ILOpCode.Rem_un => Evidence.Division,
                >= ILOpCode.Add_ovf and <= ILOpCode.Sub_ovf_un or >= ILOpCode.Conv_ovf_i1_un and <= ILOpCode.Conv_ovf_u_un or
                    >= ILOpCode.Conv_ovf_i1 and <= ILOpCode.Conv_ovf_u8 or ILOpCode.Conv_ovf_i or ILOpCode.Conv_ovf_u => Evidence.Checked,
                ILOpCode.Volatile => Evidence.Volatile,
                _ => Evidence.None
            };
            // Require an input load to exclude constant stubs like OS predicates.
            loadsArgument |= op is >= ILOpCode.Ldarg_0 and <= ILOpCode.Ldarg_3 or ILOpCode.Ldarg_s or ILOpCode.Ldarg;
            integerOnly &= op switch
            {
                >= ILOpCode.Ldarg_0 and <= ILOpCode.Ldarg_3 or ILOpCode.Ldarg_s or ILOpCode.Ldarg or
                >= ILOpCode.Ldc_i4_m1 and <= ILOpCode.Ldc_i8 or ILOpCode.Nop or ILOpCode.Dup or ILOpCode.Pop or
                ILOpCode.Add or ILOpCode.Sub or ILOpCode.Mul or >= ILOpCode.And and <= ILOpCode.Not or
                >= ILOpCode.Ceq and <= ILOpCode.Clt_un or >= ILOpCode.Conv_i1 and <= ILOpCode.Conv_i8 or
                ILOpCode.Conv_u1 or ILOpCode.Conv_u2 or ILOpCode.Conv_u4 or ILOpCode.Conv_u8 => il.RemainingBytes > 0,
                ILOpCode.Ret => il.RemainingBytes == 0,
                _ => false
            };
        }
        return (evidence, integerOnly && loadsArgument);
    }
}
