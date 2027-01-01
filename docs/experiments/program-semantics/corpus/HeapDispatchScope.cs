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

    internal static void Report(string sdk, string[] paths, bool prefix = false, bool sequence = false)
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

        // The original 117 callers also check types, stack and premises.
        // Cross-check the targets of every other success in its own image.
        var assemblies = new Dictionary<string, IAssemblySymbol>();
        using var caller = prefix ? new PEReader(File.OpenRead(cs.FilePath!)) : null;
        var node = prefix ? ResultField(common.FilePath!) : default;
        int total = 0, complete = 0, one = 0, two = 0, prefixes = 0;
        var targets = new HashSet<int>();
        int ordinary = 0, conditional = 0, lists = 0, tokens = 0;
        var green = new List<(AnalysisSession, HeapCallSite, int)>();
        var secondTargets = new HashSet<int>();
        Console.WriteLine("image\ttoken\tkey\tcohort\tstatus\tdeclaration\timplementation\ttarget\tresult\tcall\tcontinuation\tdepth\twork" +
            (prefix ? "\tprefix-status\tfield-token\tresult-field\tnon-null\tprefix-work" : "") +
            (sequence ? "\tsequence-status\tsecond-call\tsecond-continuation\topcode\tsecond-declaration\tsecond-implementation" +
                "\tsecond-result\tinitializations\tstack\tsequence-work\tsequence-total-work" : ""));
        HeapScope.Report(sdk, paths, bindings: true, instances: true, dispatch: Inspect);
        Console.Error.WriteLine($"instances={total}\tbound={complete}\tAttributeLists={one + two}\ttargets={targets.Count}" +
            $"\tdepth-1={one}\tdepth-2={two}");
        if (prefix) Console.Error.WriteLine($"prefixes={prefixes}\tchecked={one + two}\tpoints={5 * (one + two)}");
        if (sequence)
        {
            Console.Error.WriteLine($"two-calls={ordinary}\tadditional-initialized={conditional}\tSyntaxTokenList={lists}" +
                $"\tSyntaxToken={tokens}\tsecond-targets={secondTargets.Count}");
            if ((lists, tokens, secondTargets.Count) != (80, 37, 50))
                throw new InvalidDataException("Review second SDK calls");
            CheckGreen(cs.FilePath!, common.FilePath!, withLibrary, library, green);
        }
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
                    $"\t{summary.Work}") + (sequence ? Sequence(pair ?? session, path, receiver, key, il, cohort, call) : ""));
        }

        string Sequence(AnalysisSession session, string path, string receiver, string key,
            ReadOnlySpan<byte> il, bool cohort, HeapCallSite site)
        {
            var direct = session.BindCallSequence(key, 2);
            // In this fixed order, compare asking for all premises once
            // with a default query followed by a retry on every failure.
            // The default query also serves as an independent control.
            var result = session.BindCallSequenceAssumingInitializedTypes(key, 2);
            long work = direct.Complete ? direct.Work : direct.Work + result.Work;
            static IEnumerable<(string, int?, int?)> Origins(HeapCallSequence s) =>
                s.Stack.Select(v => (v.Type, v.Argument, v.CallIndex));
            if (direct.Complete && (!result.Complete || !direct.Calls.SequenceEqual(result.Calls) ||
                !Origins(direct).SequenceEqual(Origins(result)) ||
                !direct.Dependencies.ToHashSet().SetEquals(result.Dependencies)))
                throw new InvalidDataException("Changed unconditional sequence: " + key);
            if (!result.Complete)
            {
                if (cohort) throw new InvalidDataException($"{key} {result.Reason}");
                return $"\t{result.Reason}{new string('\t', 9)}{result.Work}\t{work}";
            }
            if (result.RequiredInitializations.IsEmpty != direct.Complete || result.Calls.Length != 2)
                throw new InvalidDataException("Review sequence prerequisites: " + key);
            if (direct.Complete) ordinary++;
            else conditional++;
            var second = result.Calls[1];
            if (cohort)
            {
                CheckSequence(withLibrary, library, il, site, result);
                if (direct.Complete)
                {
                    lists++;
                    green.Add((session, site, second.ImplementationToken));
                }
                else tokens++;
                secondTargets.Add(second.ImplementationToken);
            }
            else
            {
                if (!assemblies.TryGetValue(path, out var image))
                {
                    string file = Path.Combine(sdk, path);
                    if (file == cs.FilePath) image = withLibrary;
                    else if (file == common.FilePath) image = library;
                    else
                    {
                        var reference = MetadataReference.CreateFromFile(file);
                        image = (IAssemblySymbol)linked.AddReferences(reference).GetAssemblyOrModuleSymbol(reference)!;
                    }
                    assemblies.Add(path, image);
                }
                CheckTargets(image, receiver, il, result);
            }
            string types = string.Join(",", result.RequiredInitializations.Select(i => i.TypeName));
            string stack = string.Join(",", result.Stack.Select(v => v.Argument.HasValue ? $"arg{v.Argument}" : $"call{v.CallIndex}"));
            return $"\t{(direct.Complete ? "default" : "conditional")}\t{second.CallOffset}\t{second.ContinuationOffset}" +
                $"\t{(second.IsCallVirt ? "callvirt" : "call")}\t{second.DeclarationToken:X8}\t{second.ImplementationToken:X8}" +
                $"\t{second.ResultType}\t{types}\t{stack}\t{result.Work}\t{work}";
        }
    }

    // Verify the receiver immediately before GreenNode.GetSlot(1). Reuse
    // the successful first call's heap; do not assume a red/green type pairing.
    private static void CheckGreen(string primary, string common, IAssemblySymbol image, IAssemblySymbol library,
        List<(AnalysisSession Session, HeapCallSite Site, int Target)> entries)
    {
        const string node = "Microsoft.CodeAnalysis.SyntaxNode";
        const string green = "Microsoft.CodeAnalysis.GreenNode";
        const string getter = node + ".get_Green(this " + node + ")";
        const string field = node + ".<Green>k__BackingField";
        const string syntax = "Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax.";
        const string token = syntax + "SyntaxToken";
        using var pe = new PEReader(File.OpenRead(primary));
        using var lib = new PEReader(File.OpenRead(common));
        var md = pe.GetMetadataReader();
        var other = lib.GetMetadataReader();
        byte[] Code(int id) => pe.GetMethodBody(md.GetMethodDefinition(
            (MethodDefinitionHandle)MetadataTokens.EntityHandle(id)).RelativeVirtualAddress).GetILBytes()!;
        bool Member(int row, string type, string name, string signature)
        {
            var m = md.GetMemberReference(MetadataTokens.MemberReferenceHandle(row));
            var owner = md.GetTypeReference((TypeReferenceHandle)m.Parent);
            return md.GetString(owner.Namespace) + "." + md.GetString(owner.Name) == type &&
                md.StringComparer.Equals(m.Name, name) && Convert.ToHexString(md.GetBlobBytes(m.Signature)) == signature;
        }
        var method = other.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(0x1bb4));
        var storage = other.GetFieldDefinition(MetadataTokens.FieldDefinitionHandle(0xbf3));
        if (!Member(0xc6e, node, "get_Green", "20001288E9") || !Member(0x1d43, green, "GetSlot", "20011288E908") ||
            !other.StringComparer.Equals(method.Name, "get_Green") || !other.StringComparer.Equals(storage.Name, "<Green>k__BackingField") ||
            method.GetDeclaringType() != storage.GetDeclaringType() ||
            lib.GetMethodBody(method.RelativeVirtualAddress).GetILBytes() is not [2, 0x7b, 0xf3, 0xb, 0, 4, 0x2a] ||
            Code(0x060048b5) is not [2, 0x28, 0x6e, 0xc, 0, 0xa, 0x74, 0x99, 4, 0, 2, 0x2a])
            throw new InvalidDataException("Review get_Green and GetSlot operands");

        var slot = library.GetTypeByMetadataName(green)!.GetMembers("GetSlot").OfType<IMethodSymbol>().Single();
        IMethodSymbol Override(string name)
        {
            var type = image.GetTypeByMetadataName(name)!;
            var body = type.GetMembers("GetSlot").OfType<IMethodSymbol>().Single();
            for (var m = body.OverriddenMethod; m != null; m = m.OverriddenMethod)
                if (SymbolEqualityComparer.Default.Equals(m, slot)) return body;
            throw new InvalidDataException("Unrelated GetSlot: " + name);
        }

        // A different legal field value leads to a different body with no ret.
        // The call before throw can itself fail. Do not infer an exception type.
        var alternative = Override(token);
        if (slot.MetadataToken != 0x06001a9c || alternative.MetadataToken != 0x06005f93 ||
            Code(alternative.MetadataToken) is not [0x72, _, _, _, _, 0x1f, _, 0x28, _, _, _, _, 0x7a])
            throw new InvalidDataException("Review SyntaxToken.GetSlot");
        int casts = 0, selected = 0;
        foreach (var (session, site, target) in entries)
        {
            string outer = site.ReceiverType!, inner = syntax + outer[(outer.LastIndexOf('.') + 1)..];
            var il = Code(target);
            if (il is not [2, 0x28, _, _, _, _, 0x17, 0x6f, 0x43, 0x1d, 0, 0xa, ..])
                throw new InvalidDataException("Review get_Modifiers IL: " + outer);
            bool cast = BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(2)) switch
            {
                0x0a000c6e => false,
                0x060048b5 when target == 0x060048b9 => true,
                _ => throw new InvalidDataException(outer)
            };
            if (cast) casts++;
            string key = cast ? $"{outer}.get_Green(this {outer})" : getter;
            // No inner type supplied. A field path identifies the receiver
            // without choosing a concrete value or a virtual implementation.
            var projection = session.AnalyzeHeapOnAssumingInitializedTypes(key, outer);
            var path = projection.AnalyzeReadPaths();
            if (!path.Complete || path.Reads is not [{ Method: getter }] ||
                path.ReturnPath.Argument != 0 || !path.ReturnPath.Fields.SequenceEqual([new(node, "<Green>k__BackingField")]) ||
                path.Conditions.Length != (cast ? 2 : 1) || path.Conditions[0] is not { ReadsBefore: 0, TargetType: null } ||
                cast && (path.Conditions[1].TargetType != inner || path.Conditions[1].ReadsBefore != 1) ||
                !path.RequiredInitializations.Select(t => t.TypeName)
                    .SequenceEqual(cast ? [syntax + "CSharpSyntaxNode", green] : [green]) ||
                projection.AnalyzeEffects() is not { NoEscape: Verdict.Proved, NoExternalWrite: Verdict.Proved,
                    NoExternalRead: Verdict.Unknown })
                throw new InvalidDataException(path.Reason ?? "Unexpected projection: " + key);
            var read = session.AnalyzeHeapOnAssumingInitializedTypes(key, outer, runtimeTypes: [inner, token]);
            var first = session.AnalyzeFirstCall(site.Method);
            if (!first.Complete || first.Site.ImplementationToken != site.ImplementationToken ||
                read.RuntimeReceiverType != outer || read.DefinitionToken != (cast ? 0x060048b5 : 0x06001bb4) ||
                read.ResultType != (cast ? inner : green) || !read.Parameters.SequenceEqual([cast ? outer : node]) ||
                !read.Dependencies.Contains(new(getter, Common, EvidenceKind.IL)) ||
                !read.RequiredInitializations.Select(t => t.TypeName).SequenceEqual([syntax + "CSharpSyntaxNode", token, green]) ||
                session.AnalyzeHeapOn(key, outer).Complete)
                throw new InvalidDataException(first.Reason ?? read.Reason ?? key);
            // The name pairing chooses a test input only. Resolve and check
            // the implementation independently on that exact inner type.
            var targetSlot = Override(inner);
            var fields = HeapSlotScope.GetSlotFields(targetSlot.ContainingType, Code(targetSlot.MetadataToken));
            var body = session.AnalyzeHeapOverrideAssumingInitializedTypes($"{inner}.GetSlot(this {inner},int)");
            if (!body.Complete || body.DefinitionToken != targetSlot.MetadataToken ||
                body.RequiredInitializations.Except(read.RequiredInitializations).Any())
                throw new InvalidDataException(body.Reason ?? inner);
            var input = new HeapState().Object(1, outer).Object(2, inner).Object(3, token)
                .Field(1, "attributeLists", Ref(1)).Field(2, fields[1].Name, Null);
            if (projection.Evaluate(input.Field(1, field, Ref(3)), Ref(1)).Outcome != HeapOutcome.Unknown)
                throw new InvalidDataException("Missing runtime evidence: " + key);
            foreach (var value in new[] { Null, Ref(2), Ref(3) })
            {
                var state = input.Field(1, field, value);
                var hit = first.Evaluate(state, Ref(1));
                if (hit.After != state || hit.Reference != Ref(1) || hit.Accesses is not [{ External: true, Write: false } a] ||
                    a.Location != HeapLocation.Field(1, "attributeLists") || a.Value != Ref(1))
                    throw new InvalidDataException("Expected attribute list hit: " + site.Method);
                var r = read.Evaluate(hit.After, Ref(1));
                if (!r.Complete || r.After != state || r.Effects is not [{ Write: false, External: true } e] ||
                    e.Site != getter + " IL_0001" || e.Location != HeapLocation.Field(1, field) || e.Value != value ||
                    (cast && value == Ref(3) ? r.Exception != nameof(InvalidCastException) || r.FaultSite != key + " IL_0006" :
                        r.Outcome != HeapOutcome.Returned || r.ReturnValue != value || !r.ReturnDependencies.SequenceEqual([e.Location])))
                    throw new InvalidDataException(r.Reason ?? "Wrong GetSlot receiver: " + site.Method);
                if (value != Ref(2)) continue;
                var result = body.Evaluate(r.After, r.ReturnValue!.Value, Int(1));
                if (result.Outcome != HeapOutcome.Returned || result.ReturnValue != Null || result.After != state ||
                    result.Effects is not [{ External: true, Write: false } access] ||
                    access.Location != HeapLocation.Field(2, fields[1].Name))
                    throw new InvalidDataException(result.Reason ?? site.Method);
                selected++;
            }
        }
        var groups = entries.GroupBy(e => e.Target).ToArray();
        if (selected != 80 || casts != 1 || !groups.GroupBy(g => g.Count()).OrderBy(g => g.Key)
            .Select(g => (g.Key, g.Count())).SequenceEqual([(1, 8), (2, 3), (3, 9), (4, 2), (5, 5), (6, 1)]))
            throw new InvalidDataException("Review GetSlot receiver cohort");
        Console.Error.WriteLine($"modifiers={groups.Length}\tgreen-direct={entries.Count - casts}\tgreen-cast={casts}" +
            $"\tpoints={entries.Count * 3}\tselected={selected}");
    }

    private static void CheckTargets(IAssemblySymbol image, string receiver, ReadOnlySpan<byte> il, HeapCallSequence sequence)
    {
        var start = image.GetTypeByMetadataName(receiver);
        if (start is not { IsSealed: true, IsAbstract: false }) throw new InvalidDataException(receiver);
        foreach (var call in sequence.Calls)
        {
            var bytes = il[call.CallOffset..];
            int token = BinaryPrimitives.ReadInt32LittleEndian(bytes[1..]);
            if (bytes[0] is not (0x28 or 0x6f) || call.IsCallVirt != (bytes[0] == 0x6f) ||
                call.DeclarationToken != token || call.ContinuationOffset != call.CallOffset + 5)
                throw new InvalidDataException("Unexpected call operand in " + sequence.Method);
            IMethodSymbol? target = null;
            for (var type = start; type != null && target == null &&
                SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, image); type = type.BaseType)
            {
                foreach (var candidate in type.GetMembers().OfType<IMethodSymbol>())
                {
                    for (var m = candidate; m != null; m = call.IsCallVirt ? m.OverriddenMethod : null)
                    {
                        if (m.MetadataToken != token || !SymbolEqualityComparer.Default.Equals(m.ContainingAssembly, image))
                            continue;
                        if (target != null) throw new InvalidDataException("Ambiguous target in " + sequence.Method);
                        target = candidate;
                    }
                }
            }
            if (target is not { IsAbstract: false, IsStatic: false, Parameters.IsEmpty: true } ||
                target.MetadataToken != call.ImplementationToken)
                throw new InvalidDataException("Unexpected target in " + sequence.Method);
        }
    }

    private static void CheckSequence(IAssemblySymbol assembly, IAssemblySymbol library, ReadOnlySpan<byte> il,
        HeapCallSite site, HeapCallSequence result)
    {
        // Only ExpressionStatementSyntax.WithExpression retains argument 1 between the two results.
        int offset = il[7..] switch
        {
            [2, 0x28 or 0x6f, ..] => 8,
            [3, 2, 0x28, ..] => 9,
            _ => throw new InvalidDataException("Unexpected continuation: " + site.Method)
        };
        bool virt = il[offset] == 0x6f;
        int declaration = BinaryPrimitives.ReadInt32LittleEndian(il[(offset + 1)..]);
        bool Matches(IMethodSymbol? getter)
        {
            for (var m = getter; m != null; m = virt ? m.OverriddenMethod : null)
                if (m.MetadataToken == declaration && SymbolEqualityComparer.Default.Equals(m.ContainingAssembly, assembly))
                    return true;
            return false;
        }
        var receiver = assembly.GetTypeByMetadataName(site.ReceiverType!)!;
        var target = receiver.GetMembers().OfType<IPropertySymbol>().Select(p => p.GetMethod).Single(Matches)!;
        string type = target.ReturnType.ToDisplayString();
        string method = $"{site.ReceiverType}.{target.MetadataName}(this {site.ReceiverType})";
        var first = result.Calls[0];
        var second = result.Calls[1];
        if (target.IsAbstract || !target.Parameters.IsEmpty || target.ReturnType is not INamedTypeSymbol value ||
            value.TypeKind != TypeKind.Struct || !SymbolEqualityComparer.Default.Equals(value.ContainingAssembly, library) ||
            type is not ("Microsoft.CodeAnalysis.SyntaxToken" or "Microsoft.CodeAnalysis.SyntaxTokenList") ||
            value.StaticConstructors.IsEmpty != (type == "Microsoft.CodeAnalysis.SyntaxTokenList") ||
            (value.StaticConstructors.IsEmpty ? !result.RequiredInitializations.IsEmpty :
                !result.RequiredInitializations.SequenceEqual([new(library.Identity.GetDisplayName(), type, Common)])) ||
            !result.Dependencies.Contains(new(type, Common, EvidenceKind.ImplementationType)) ||
            result.Dependencies.Contains(new(type + ".cctor", Common, EvidenceKind.AssumedInitialization)) ==
                value.StaticConstructors.IsEmpty ||
            !result.Dependencies.Contains(new(method, CSharp, EvidenceKind.IL)) ||
            first.CallOffset != 2 || first.ContinuationOffset != 7 || !first.IsCallVirt ||
            first.DeclarationToken != site.DeclarationToken || first.ImplementationToken != site.ImplementationToken ||
            first.ResultType != site.ResultType || second.DeclarationToken != declaration ||
            second.ImplementationToken != target.MetadataToken || second.ResultType != type ||
            second.IsCallVirt != virt || second.CallOffset != offset || second.ContinuationOffset != offset + 5)
            throw new InvalidDataException("Wrong SDK call sequence: " + site.Method);

        var expected = new List<(string Type, int? Argument, int? CallIndex)>
            { (site.ReceiverType!, 0, null), (site.ResultType!, null, 0) };
        if (offset == 9) expected.Add(("Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax", 1, null));
        expected.Add((type, null, 1));
        if (!result.Stack.Select(v => (v.Type, v.Argument, v.CallIndex)).SequenceEqual(expected))
            throw new InvalidDataException("Wrong SDK stack: " + site.Method);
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
