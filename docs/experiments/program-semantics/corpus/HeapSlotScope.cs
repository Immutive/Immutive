using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapSlotScope
{
    private const string CSharp = "2aa6967987b536528e2711f97d79e785123333176869d5d88296898ec712f7f2";
    private const string Common = "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70";
    private const string Green = "Microsoft.CodeAnalysis.GreenNode";

    internal static void Report(string sdk)
    {
        byte[] Image(string name, string hash)
        {
            var bytes = File.ReadAllBytes(Path.Combine(sdk, "DotnetTools", "dotnet-format", name + ".dll"));
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != hash) throw new InvalidDataException(name);
            return bytes;
        }
        var primary = Image("Microsoft.CodeAnalysis.CSharp", CSharp);
        var library = Image("Microsoft.CodeAnalysis", Common);
        var cs = MetadataReference.CreateFromImage(primary);
        var common = MetadataReference.CreateFromImage(library);
        string pack = Path.GetFullPath(Path.Combine(sdk, "../../packs/Microsoft.NETCore.App.Ref/10.0.16/ref/net10.0"));
        var platform = Directory.EnumerateFiles(pack, "*.dll").Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("Slots", references: [.. platform, cs, common], options:
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, metadataImportOptions: MetadataImportOptions.All));
        var a = (IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(cs)!;
        var b = (IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(common)!;
        var root = b.GetTypeByMetadataName(Green)!;
        var slot = root.GetMembers("GetSlot").OfType<IMethodSymbol>().Single();
        var equality = SymbolEqualityComparer.Default;
        bool Overrides(IMethodSymbol method)
        {
            for (var m = method.OverriddenMethod; m != null; m = m.OverriddenMethod)
                if (equality.Equals(m.OriginalDefinition, slot)) return true;
            return false;
        }

        using var pe = new PEReader(new MemoryStream(primary, writable: false));
        var md = pe.GetMetadataReader();
        var session = new AnalysisSession(implementation: primary, heapDependency: library);
        var implementations = new HashSet<(string, int)>();
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int types = 0, switches = 0, branches = 0, complete = 0, points = 0, references = 0;
        bool composed = false;
        Console.WriteLine("token\tkey\tshape\tslots\tstatus\tpoints\teffect-work\tinitializations");
        foreach (var assembly in new[] { a, b })
        foreach (var type in Types(assembly.GlobalNamespace))
        {
            if (type.TypeKind != TypeKind.Class || type.IsAbstract || !Bases(type).Any(t => equality.Equals(t, root))) continue;
            types++;
            var method = Bases(type).SelectMany(t => t.GetMembers("GetSlot").OfType<IMethodSymbol>()).First(Overrides);
            if (method.IsAbstract) throw new InvalidDataException(type.ToDisplayString());
            implementations.Add((method.ContainingAssembly.Name, method.MetadataToken));
            if (type.ContainingType != null || type.IsGenericType || !type.IsSealed ||
                !equality.Equals(method.ContainingType, type)) continue;
            if (!equality.Equals(assembly, a)) throw new InvalidDataException(type.ToDisplayString());
            var handle = (MethodDefinitionHandle)MetadataTokens.EntityHandle(method.MetadataToken);
            var il = pe.GetMethodBody(md.GetMethodDefinition(handle).RelativeVirtualAddress).GetILContent().AsSpan();
            var fields = GetSlotFields(type, il);
            if (il[1] == 0x45) switches++;
            else branches++;
            string owner = type.ToDisplayString(), key = $"{owner}.GetSlot(this {owner},int)";
            string row = $"{method.MetadataToken:X8}\t{key}\t{(il[1] == 0x45 ? "switch" : "branch")}\t{fields.Length}";
            var plain = session.AnalyzeHeapOverride(key);
            var result = session.AnalyzeHeapOverrideAssumingInitializedTypes(key);
            // Every receiver derives from both CSharpSyntaxNode and GreenNode, each with a .cctor.
            if (plain.Complete) throw new InvalidDataException("Missing initialization assumptions: " + key);
            if (!result.Complete)
            {
                string reason = result.Reason!.Split(": ").Last();
                reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
                Console.WriteLine($"{row}\t{result.Reason}\t0\t-\t-");
                continue;
            }

            var expected = fields.SelectMany(f => Bases((INamedTypeSymbol)f.Type)).Concat(Bases(type))
                .Where(t => !t.StaticConstructors.IsEmpty).Select(t => new TypeInitialization(
                    t.ContainingAssembly.Identity.GetDisplayName(), t.OriginalDefinition.ToDisplayString(),
                    equality.Equals(t.ContainingAssembly, a) ? CSharp : Common)).ToHashSet();
            var effects = result.AnalyzeEffects();
            if (result.DefinitionToken != method.MetadataToken || result.ResultType != Green ||
                !expected.SetEquals(result.RequiredInitializations) ||
                expected.Any(t => !result.Dependencies.Contains(
                    new(t.TypeName + ".cctor", t.Version, EvidenceKind.AssumedInitialization))) ||
                !result.Dependencies.Contains(new(key, CSharp, EvidenceKind.IL)) ||
                effects is not { NoExternalRead: Verdict.Unknown, NoExternalWrite: Verdict.Proved, NoEscape: Verdict.Proved } ||
                effects.PossibleExternalReads.Length != fields.Length)
                throw new InvalidDataException(effects.Reason ?? key);
            references += Check(result, owner, fields);
            if (method.MetadataToken == 0x060068c4)
            {
                CheckComposition(session, pe, a, b, slot, result, fields[1].Name);
                composed = true;
            }
            complete++;
            points += fields.Length + 4;
            Console.WriteLine($"{row}\tconditional\t{fields.Length + 4}\t{effects.Work}\t" +
                string.Join(",", result.RequiredInitializations.Select(t => t.TypeName)));
        }
        foreach (var pair in reasons) Console.Error.WriteLine($"{pair.Key}\t{pair.Value}");
        Console.Error.WriteLine($"types={types}\timplementations={implementations.Count}\tswitch={switches}\tbranch={branches}" +
            $"\tcomplete={complete}\tpoints={points}\tnull-receivers={complete}\tnon-null-fields={references}");
        if ((types, implementations.Count, switches, branches) != (264, 255, 168, 82))
            throw new InvalidDataException("Review SDK GetSlot selection");
        if (!composed || (complete, points, references) != (250, 1950, 630))
            throw new InvalidDataException("Review SDK GetSlot translations and checked points");
    }

    // Check the complete layouts in these fixed images. Each table displacement
    // is relative to the end of the table. Every arm reads one field of this.
    internal static IFieldSymbol[] GetSlotFields(INamedTypeSymbol type, ReadOnlySpan<byte> il)
    {
        int n = il switch
        {
            [3, 0x2c, 2, 0x14, 0x2a, ..] => 1,
            [3, 0x2c, 6, 3, 0x17, 0x2e, 11, 0x2b, 18, ..] => 2,
            [3, 0x45, >= 3 and <= 13, 0, 0, 0, ..] => il[2],
            _ => throw new InvalidDataException(type.Name)
        };
        int start = n == 1 ? 5 : n == 2 ? 9 : 8 + 4 * n;
        if (n > 2 && (il[start - 2] != 0x2b || il[start - 1] != 9 * n) ||
            n > 1 && il[(start + 9 * n)..] is not [0x14, 0x0a, 6, 0x2a])
            throw new InvalidDataException(type.Name);
        var fields = new IFieldSymbol[n];
        for (int i = 0; i < n; i++)
        {
            var arm = il[(start + 9 * i)..];
            if (n > 2 && BinaryPrimitives.ReadInt32LittleEndian(il[(6 + 4 * i)..]) != 2 + 9 * i ||
                arm is not [2, 0x7b, _, _, _, 4, ..] ||
                (n == 1 ? arm[6..] is not [0x2a] : arm[6] != 0x0a || arm[7] != 0x2b || arm[8] != 2 + 9 * (n - i - 1)))
                throw new InvalidDataException(type.Name);
            int token = BinaryPrimitives.ReadInt32LittleEndian(arm[2..]);
            fields[i] = type.GetMembers().OfType<IFieldSymbol>().Single(f => f.MetadataToken == token && !f.IsStatic);
        }
        return fields;
    }

    private static int Check(HeapSummary method, string owner, IFieldSymbol[] fields)
    {
        var state = new HeapState().Object(1, owner);
        foreach (var field in fields) state = state.Field(1, field.Name, Null);
        if (method.Evaluate(state, Null, Int(0)) is not { Exception: nameof(NullReferenceException), Effects.IsEmpty: true })
            throw new InvalidDataException(method.Method);
        foreach (int index in Enumerable.Range(-1, fields.Length + 2).Append(int.MinValue).Append(int.MaxValue))
        {
            var r = method.Evaluate(state, Ref(1), Int(index));
            HeapLocation[] reads = (uint)index < (uint)fields.Length ? [Field(1, fields[index].Name)] : [];
            if (r.Outcome != HeapOutcome.Returned || r.ReturnValue != Null ||
                !r.ControlDependencies.ToHashSet().SetEquals([Argument(0), Argument(1)]) ||
                !r.ReturnDependencies.SequenceEqual(reads) || !r.Effects.Select(e => e.Location).SequenceEqual(reads) ||
                r.Effects.Any(e => e.Write || !e.External || e.Value != Null || !e.DataDependencies.SequenceEqual(reads)))
                throw new InvalidDataException($"{method.Method}({index}) {r.Reason}");
        }

        // Check identity as well as the selected location. A declared
        // abstract class alone is no evidence for a concrete runtime type.
        int references = 0;
        for (int i = 0; i < fields.Length; i++)
        {
            var field = fields[i];
            if (field.Type is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false } type) continue;
            var input = state.Object(2, type.OriginalDefinition.ToDisplayString()).Field(1, field.Name, Ref(2));
            var r = method.Evaluate(input, Ref(1), Int(i));
            if (r.ReturnValue != Ref(2) || r.Effects is not [{ Write: false, External: true } read] ||
                read.Location != Field(1, field.Name) || read.Value != Ref(2) ||
                !r.ReturnDependencies.SequenceEqual([read.Location]))
                throw new InvalidDataException($"{method.Method}({i}) reference: {r.Reason}");
            references++;
        }
        return references;
    }

    private static void CheckComposition(AnalysisSession session, PEReader pe, IAssemblySymbol client,
        IAssemblySymbol library, IMethodSymbol slot, HeapSummary body, string selected)
    {
        const string syntax = "Microsoft.CodeAnalysis.CSharp.Syntax.";
        const string outer = syntax + "NamespaceDeclarationSyntax";
        const string inner = syntax + "InternalSyntax.NamespaceDeclarationSyntax";
        const string token = syntax + "InternalSyntax.SyntaxToken";
        const string entry = outer + ".WithName(this " + outer + "," + syntax + "NameSyntax)";
        const string green = "Microsoft.CodeAnalysis.SyntaxNode.<Green>k__BackingField";
        var md = pe.GetMetadataReader();
        byte[] Code(int row) => pe.GetMethodBody(md.GetMethodDefinition(
            MetadataTokens.MethodDefinitionHandle(row)).RelativeVirtualAddress).GetILBytes()!;

        var sequence = session.BindCallSequence(entry, 2);
        var first = session.AnalyzeFirstCall(entry);
        var cast = session.AnalyzeHeapAssumingInitializedTypes(outer + ".get_Green(this " + outer + ")",
            runtimeTypes: [token]);
        if (!first.Complete || !sequence.Complete || !cast.Complete)
            throw new InvalidDataException(first.Reason ?? sequence.Reason ?? cast.Reason);
        var assumptions = ((ISemanticSummary)first).RequiredInitializations.Concat(sequence.RequiredInitializations)
            .Concat(cast.RequiredInitializations).Concat(body.RequiredInitializations).ToHashSet();
        if (assumptions.Count != 3 || !assumptions.SetEquals(body.RequiredInitializations))
            throw new InvalidDataException("Review cross-image premises");
        // There is only one cast between the first result and the next
        // dispatch. Unlike the other 79 callers, success identifies a sealed type.
        var member = md.GetMemberReference(MetadataTokens.MemberReferenceHandle(0x1d43));
        var parent = md.GetTypeReference((TypeReferenceHandle)member.Parent);
        var receiver = client.GetTypeByMetadataName(inner)!;
        if (receiver is not { IsSealed: true, MetadataToken: 0x02000499 } ||
            first.Site.ImplementationToken != sequence.Calls[0].ImplementationToken ||
            first.Site.ContinuationOffset != 7 || first.Site.RetainedReceivers != 1 ||
            !first.RequiresNonNullValue || first.ReturnSource.Fields[0].Name != "attributeLists" ||
            sequence.Calls[1] is not { CallOffset: 8, ImplementationToken: 0x060048b9 } ||
            Code(0x48b9) is not [2, 0x28, 0xb5, 0x48, 0, 6, 0x17, 0x6f, 0x43, 0x1d, 0, 0xa, ..] ||
            cast.DefinitionToken != 0x060048b5 || cast.ResultType != inner ||
            Code(0x48b5) is not [2, 0x28, 0x6e, 0x0c, 0, 0xa, 0x74, 0x99, 4, 0, 2, 0x2a] ||
            md.GetString(parent.Namespace) + "." + md.GetString(parent.Name) != Green ||
            !md.StringComparer.Equals(member.Name, slot.MetadataName) ||
            Convert.ToHexString(md.GetBlobBytes(member.Signature)) != "20011288E908" ||
            !SymbolEqualityComparer.Default.Equals(slot.ContainingAssembly, library) ||
            slot.MetadataToken != 0x06001a9c || body.DefinitionToken != 0x060068c4 || body.Parameters[0] != inner)
            throw new InvalidDataException("Review the bridge to GetSlot(1)");

        var input = new HeapState().Object(1, outer).Object(2, inner).Object(3, token)
            .Field(1, first.ReturnSource.Fields[0].Name, Ref(1));
        foreach (var value in new[] { Null, Ref(3), Ref(2) })
        {
            var state = input.Field(1, green, value).Field(2, selected, Ref(3));
            var hit = first.Evaluate(state, Ref(1));
            if (hit.After != state || hit.Reference != Ref(1) || hit.Accesses.Length != 1)
                throw new InvalidDataException("Expected a cache hit");
            var path = cast.Evaluate(hit.After, Ref(1));
            if (path.Effects is not [{ Write: false } read] || read.Location != Field(1, green) ||
                read.Value != value || path.After != state)
                throw new InvalidDataException(path.Reason ?? "Lost the green read");
            if (value == Ref(3))
            {
                if (path.Exception != nameof(InvalidCastException))
                    throw new InvalidDataException("Cast must fault before dispatch");
                continue;
            }
            if (path.ReturnValue != value) throw new InvalidDataException("Changed receiver");
            // A null check precedes any execution of the chosen body.
            var result = body.Evaluate(path.After, value, Int(1));
            if (value == Null ? result.Exception != nameof(NullReferenceException) || !result.Effects.IsEmpty :
                result.ReturnValue != Ref(3) || result.Effects is not [var access] || access.Location != Field(2, selected))
                throw new InvalidDataException(result.Reason ?? "Unexpected GetSlot(1) result");
        }
        if (body.Evaluate(input, Ref(2), Int(1)).Outcome != HeapOutcome.Unknown)
            throw new InvalidDataException("Missing slot treated as null");
    }

    private static IEnumerable<INamedTypeSymbol> Bases(INamedTypeSymbol type)
    {
        for (var t = type; t != null; t = t.BaseType) yield return t;
    }

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceOrTypeSymbol owner)
    {
        foreach (var symbol in owner.GetMembers().OfType<INamespaceOrTypeSymbol>())
        {
            if (symbol is INamedTypeSymbol type) yield return type;
            foreach (var child in Types(symbol)) yield return child;
        }
    }
}
