using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapDispatchScope
{
    private const string CSharp = "2aa6967987b536528e2711f97d79e785123333176869d5d88296898ec712f7f2";
    private const string Common = "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70";
    private const string List = "Microsoft.CodeAnalysis.SyntaxList`1";
    private const string Attribute = "Microsoft.CodeAnalysis.CSharp.Syntax.AttributeListSyntax";

    internal static void Report(string sdk, string[] paths, bool prefix = false)
    {
        var format = Path.Combine(sdk, "DotnetTools", "dotnet-format");
        var cs = MetadataReference.CreateFromFile(Path.Combine(format, "Microsoft.CodeAnalysis.CSharp.dll"));
        var common = MetadataReference.CreateFromFile(Path.Combine(format, "Microsoft.CodeAnalysis.dll"));
        string pack = Path.GetFullPath(Path.Combine(sdk, "../../packs/Microsoft.NETCore.App.Ref/10.0.16/ref/net10.0"));
        var platform = Directory.EnumerateFiles(pack, "*.dll").Select(p => MetadataReference.CreateFromFile(p));
        var single = CSharpCompilation.Create("Slots", references: [.. platform, cs], options:
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, metadataImportOptions: MetadataImportOptions.All));
        var linked = single.AddReferences(common);
        var withLibrary = (IAssemblySymbol)linked.GetAssemblyOrModuleSymbol(cs)!;
        var withoutLibrary = (IAssemblySymbol)single.GetAssemblyOrModuleSymbol(cs)!;
        var library = (IAssemblySymbol)linked.GetAssemblyOrModuleSymbol(common)!;

        using var caller = prefix ? new PEReader(File.OpenRead(cs.FilePath!)) : null;
        var node = prefix ? ResultField(common.FilePath!) : default;
        int total = 0, complete = 0, one = 0, two = 0, prefixes = 0;
        var targets = new HashSet<int>();
        Console.WriteLine("image\ttoken\tkey\tcohort\tstatus\tdeclaration\timplementation\ttarget\tresult\tcall\tcontinuation\tdepth\twork" +
            (prefix ? "\tprefix-status\tfield-token\tresult-field\tnon-null\tprefix-work" : ""));
        HeapScope.Report(sdk, paths, bindings: true, instances: true, dispatch: Inspect);
        Console.Error.WriteLine($"instances={total}\tbound={complete}\tAttributeLists={one + two}\ttargets={targets.Count}" +
            $"\tdepth-1={one}\tdepth-2={two}");
        if (prefix) Console.Error.WriteLine($"prefixes={prefixes}\tchecked={one + two}\tpoints={5 * (one + two)}");
        if ((total, one, two, targets.Count) != (2973, 79, 38, 50))
            throw new InvalidDataException("Review the SDK dispatch cohort");

        void Inspect(string path, int token, string key, string receiver, MethodBodyBlock body,
            AnalysisSession session, AnalysisSession? pair)
        {
            // Select from the original caller bytes before consulting the new binder.
            var il = body.GetILContent().AsSpan();
            int slot = pair != null && il is [2, 2, 0x6f, _, _, _, _, ..]
                ? BinaryPrimitives.ReadInt32LittleEndian(il[3..]) : 0;
            bool cohort = slot is 0x06005191 or 0x06005087 or 0x06004811 or 0x06005378;
            var summary = prefix ? (pair ?? session).AnalyzeFirstCall(key) : null;
            if (summary?.Complete == true) prefixes++;
            var call = summary?.Site ?? (pair ?? session).BindFirstVirtualCall(key);
            int? field = null;
            total++;
            if (call.Complete) complete++;
            int depth = 0;
            if (cohort)
            {
                var expected = Resolve(withLibrary, library, receiver, slot);
                if (Resolve(withoutLibrary, null, receiver, slot) != expected ||
                    session.BindFirstVirtualCall(key).Complete)
                    throw new InvalidDataException("Missing dependency control: " + key);
                string target = Getter(receiver);
                if (!call.Complete || call.Method != key || call.ReceiverType != receiver ||
                    call.DeclarationToken != slot || call.ImplementationToken != expected.Token ||
                    call.Target != target || call.ResultType != $"{List}[{Attribute}]" ||
                    call.CallOffset != 2 || call.ContinuationOffset != 7 || call.RetainedReceivers != 1 ||
                    call.Declaration != Getter(expected.Owner) ||
                    !call.Dependencies.Contains(new(key, CSharp, EvidenceKind.IL)) ||
                    !call.Dependencies.Contains(new(target, CSharp, EvidenceKind.IL)) ||
                    !call.Dependencies.Contains(new(Getter(expected.Owner), CSharp, EvidenceKind.IL)) ||
                    !call.Dependencies.Contains(new(List, Common, EvidenceKind.ImplementationType)))
                    throw new InvalidDataException($"Dispatch mismatch {token:X8} {key} {call.Reason}");
                if (summary != null)
                {
                    if (session.AnalyzeFirstCall(key).Complete)
                        throw new InvalidDataException("Prefix without library: " + key);
                    field = CheckPrefix(caller!, expected.Token, receiver, node, summary);
                }
                targets.Add(expected.Token);
                depth = expected.Depth;
                if (depth == 1) one++;
                else if (depth == 2) two++;
                else throw new InvalidDataException("Unexpected override depth: " + key);
            }
            Console.WriteLine($"{path}\t{token:X8}\t{key}\t{(cohort ? "AttributeLists" : "-")}\t{call.Reason ?? "complete"}\t" +
                $"{call.DeclarationToken:X8}\t{call.ImplementationToken:X8}\t{call.Target}\t{call.ResultType}\t" +
                $"{call.CallOffset}\t{call.ContinuationOffset}\t{depth}\t{call.Work}" +
                (summary == null ? "" : $"\t{summary.Reason ?? "complete"}\t{field:X8}\t" +
                    (summary.Complete ? $"{summary.ResultField?.Name}\t{summary.RequiresNonNullValue}" : "\t") +
                    $"\t{summary.Work}"));
        }
    }

    private static string Getter(string owner) => $"{owner}.get_AttributeLists(this {owner})";

    // On a hit GetRed branches straight to ldloc.0; ret. The constructor
    // copies that reference into the sole instance field of SyntaxList<T>.
    private static HeapField ResultField(string file)
    {
        using var pe = new PEReader(File.OpenRead(file));
        var md = pe.GetMetadataReader();
        byte[] IL(int row) => pe.GetMethodBody(md.GetMethodDefinition(
            MetadataTokens.MethodDefinitionHandle(row)).RelativeVirtualAddress).GetILBytes()!;
        var list = md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(0x2C4));
        var field = list.GetFields().Select(md.GetFieldDefinition)
            .Single(f => !f.Attributes.HasFlag(System.Reflection.FieldAttributes.Static));
        if (IL(0x1BBF) is not [3, 0x50, 0x0a, 6, 0x2d, 0x29, .., 6, 0x2a] hit || hit.Length != 49 ||
            Convert.ToHexString(IL(0x1B68)) != "02037D5113000A2A" || !md.StringComparer.Equals(field.Name, "_node"))
            throw new InvalidDataException("Review GetRed and SyntaxList");
        return new($"{List}[{Attribute}]", md.GetString(field.Name));
    }

    private static int CheckPrefix(PEReader pe, int target, string receiver, HeapField node, HeapCallSummary summary)
    {
        // Use the Roslyn override token to locate the ldflda operand independently.
        var md = pe.GetMetadataReader();
        var getter = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(target));
        var il = pe.GetMethodBody(getter.RelativeVirtualAddress).GetILContent().AsSpan();
        if (il is not [2, 2, 0x7c, _, _, _, 4, ..] || Convert.ToHexString(il[7..]) != "1628A61D000A73AE1D000A2A")
            throw new InvalidDataException("Review getter IL: " + receiver);
        int token = BinaryPrimitives.ReadInt32LittleEndian(il[3..]);
        var field = md.GetFieldDefinition((FieldDefinitionHandle)MetadataTokens.EntityHandle(token));
        string name = md.GetString(field.Name);
        var source = new HeapField(receiver, name);
        if (field.GetDeclaringType() != getter.GetDeclaringType() || name != "attributeLists" ||
            Convert.ToHexString(md.GetBlobBytes(field.Signature)) != "061280B1" ||
            !summary.Complete || !summary.RequiresNonNullValue || summary.ResultField != node ||
            summary.ReturnSource is not { Argument: 0 } path || !path.Fields.SequenceEqual([source]) ||
            summary.Reads is not [var read] || read.Path.Argument != 0 || !read.Path.Fields.SequenceEqual([source]))
            throw new InvalidDataException(summary.Reason ?? "Prefix projection: " + receiver);

        var state = new HeapState().Object(1, receiver).Object(2, receiver);
        var fault = summary.Evaluate(state, Null);
        if (fault is not { Outcome: HeapOutcome.Threw, Exception: nameof(NullReferenceException), Accesses.IsEmpty: true } ||
            fault.After != state || summary.Evaluate(state, Ref(1)) is not { Outcome: HeapOutcome.Unknown, Accesses.IsEmpty: true })
            throw new InvalidDataException("Null receiver or missing cell: " + receiver);
        foreach (var value in new[] { Ref(1), Ref(2), Null })
        {
            var input = state.Field(1, name, value);
            var r = summary.Evaluate(input, Ref(1));
            if (r.Accesses is not [{ External: true, Write: false } access] ||
                access.Location != HeapLocation.Field(1, name) || access.Value != value ||
                (value == Null ? r.Outcome != HeapOutcome.Unknown :
                    r.Outcome != HeapOutcome.Returned || r.Reference != value || r.After != input))
                throw new InvalidDataException($"Prefix result for {receiver}, {value}: {r.Reason}");
        }
        return token;
    }

    // The override can still be found without Microsoft.CodeAnalysis. Its
    // generic result and the receiver's chain to Object must then be unresolved.
    private static (int Token, int Depth, string Owner) Resolve(IAssemblySymbol assembly, IAssemblySymbol? library,
        string name, int declaration)
    {
        var receiver = assembly.GetTypeByMetadataName(name);
        if (receiver is not { IsSealed: true, IsAbstract: false } ||
            receiver.GetMembers("AttributeLists").OfType<IPropertySymbol>().SingleOrDefault()?.GetMethod is not
                { IsOverride: true, IsAbstract: false } getter)
            throw new InvalidDataException("Missing SDK override: " + name);

        var equality = SymbolEqualityComparer.Default;
        var root = receiver.BaseType;
        while (root is { TypeKind: not TypeKind.Error, BaseType: not null }) root = root.BaseType;
        if (library == null
            ? root?.TypeKind != TypeKind.Error || getter.ReturnType.TypeKind != TypeKind.Error
            : root?.SpecialType != SpecialType.System_Object ||
                getter.ReturnType is not INamedTypeSymbol { TypeKind: TypeKind.Struct, TypeArguments: [var argument] } type ||
                !equality.Equals(type.OriginalDefinition, library.GetTypeByMetadataName(List)) ||
                !equality.Equals(argument, assembly.GetTypeByMetadataName(Attribute)))
            throw new InvalidDataException("Review SDK type evidence: " + name);

        int depth = 0;
        for (var slot = getter.OverriddenMethod; slot != null; slot = slot.OverriddenMethod)
        {
            depth++;
            if (slot.MetadataToken == declaration && slot.IsAbstract && slot.Parameters.IsEmpty &&
                equality.Equals(slot.ContainingAssembly, assembly))
                return (getter.MetadataToken, depth, slot.ContainingType.ToDisplayString());
        }
        throw new InvalidDataException("Missing SDK declaration: " + name);
    }
}
