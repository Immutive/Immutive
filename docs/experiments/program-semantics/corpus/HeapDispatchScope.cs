using System.Buffers.Binary;
using System.Reflection.Metadata;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class HeapDispatchScope
{
    private const string CSharp = "2aa6967987b536528e2711f97d79e785123333176869d5d88296898ec712f7f2";
    private const string Common = "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70";
    private const string List = "Microsoft.CodeAnalysis.SyntaxList`1";
    private const string Attribute = "Microsoft.CodeAnalysis.CSharp.Syntax.AttributeListSyntax";

    internal static void Report(string sdk, string[] paths)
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

        int total = 0, complete = 0, one = 0, two = 0;
        var targets = new HashSet<int>();
        Console.WriteLine("image\ttoken\tkey\tcohort\tstatus\tdeclaration\timplementation\ttarget\tresult\tcall\tcontinuation\tdepth\twork");
        HeapScope.Report(sdk, paths, bindings: true, instances: true, dispatch: Inspect);
        Console.Error.WriteLine($"instances={total}\tbound={complete}\tAttributeLists={one + two}\ttargets={targets.Count}" +
            $"\tdepth-1={one}\tdepth-2={two}");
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
            var call = (pair ?? session).BindFirstVirtualCall(key);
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
                targets.Add(expected.Token);
                depth = expected.Depth;
                if (depth == 1) one++;
                else if (depth == 2) two++;
                else throw new InvalidDataException("Unexpected override depth: " + key);
            }
            Console.WriteLine($"{path}\t{token:X8}\t{key}\t{(cohort ? "AttributeLists" : "-")}\t{call.Reason ?? "complete"}\t" +
                $"{call.DeclarationToken:X8}\t{call.ImplementationToken:X8}\t{call.Target}\t{call.ResultType}\t" +
                $"{call.CallOffset}\t{call.ContinuationOffset}\t{depth}\t{call.Work}");
        }
    }

    private static string Getter(string owner) => $"{owner}.get_AttributeLists(this {owner})";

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
