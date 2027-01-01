using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using Immutive.SemanticsAnalysis;

// Select by metadata alone. Keep inherited types, overloads and initializers in
// the denominator, even when the public name-based entry point rejects them.
internal static class HeapScope
{
    private const string Factory = "Microsoft.Build.ObjectModelRemoting.LinkedObjectsFactory";

    // Disjoint groups per body. A single unresolved operand takes
    // precedence. This is a structural inventory, not target resolution.
    private enum Targets { None, Nonvirtual, Final, Open, Indirect }

    private static Targets Classify(MetadataReader md, MethodBodyBlock body)
    {
        var group = Targets.None;
        WordScope.Inventory(body.GetILReader(), handle =>
        {
            if (handle.Kind != HandleKind.MethodDefinition) { group = Targets.Indirect; return; }
            var m = md.GetMethodDefinition((MethodDefinitionHandle)handle);
            var kind = !m.Attributes.HasFlag(MethodAttributes.Virtual) ? Targets.Nonvirtual :
                m.Attributes.HasFlag(MethodAttributes.Final) ||
                md.GetTypeDefinition(m.GetDeclaringType()).Attributes.HasFlag(TypeAttributes.Sealed)
                    ? Targets.Final : Targets.Open;
            if (kind > group) group = kind;
        });
        return group;
    }

    internal delegate void InspectInstance(string path, int token, string key, string receiver, MethodBodyBlock body,
        AnalysisSession session, AnalysisSession? pair);

    internal static void Report(string sdk, string[] paths, bool bindings, bool instances,
        HeapGetterScope? getters = null, InspectInstance? dispatch = null)
    {
        var manifest = new StringBuilder();
        var images = new HeapImageScope();
        var pathsRead = new HeapReadScope();
        var prerequisites = new HeapPrerequisites();
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var targets = new int[Enum.GetValues<Targets>().Length];
        int total = 0, complete = 0, empty = 0;
        int selected = 0, conditional = 0, nullChecks = 0, replayed = 0;
        bool checkedFactory = false;
        if (getters == null && dispatch == null) Console.WriteLine("image\ttoken\tvisibility\tkey\tresult\targuments\tstatus\til" +
            (bindings ? "\tbound\tafter-initialization" : ""));
        foreach (string path in paths)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(sdk, path));
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var header = pe.PEHeaders.CorHeader!;
            if (header.ManagedNativeHeaderDirectory.Size != 0 || !header.Flags.HasFlag(CorFlags.ILOnly)) continue;
            var md = pe.GetMetadataReader();
            string version = Convert.ToHexStringLower(SHA256.HashData(bytes));
            string image = $"{path}\t{md.MethodDefinitions.Count}\t{version}";
            manifest.Append(image).Append('\n');
            Console.Error.WriteLine(image);
            var pair = bindings && path == "DotnetTools/dotnet-format/Microsoft.CodeAnalysis.CSharp.dll"
                ? new AnalysisSession(implementation: bytes, options: AnalysisOptions.Offline,
                    heapDependency: File.ReadAllBytes(Path.Combine(sdk, "DotnetTools/dotnet-format/Microsoft.CodeAnalysis.dll")))
                : null;
            if (getters != null)
            {
                getters.Scan(md, pair ?? new AnalysisSession(implementation: bytes, options: AnalysisOptions.Offline), path, version);
                continue;
            }
            var session = new AnalysisSession(implementation: bytes, options: AnalysisOptions.Offline);
            if (dispatch == null && instances && pair != null) HeapImageScope.Getters(md, pe, session, pair, version);
            foreach (var handle in md.MethodDefinitions)
            {
                var m = md.GetMethodDefinition(handle);
                var t = md.GetTypeDefinition(m.GetDeclaringType());
                string name = md.GetString(m.Name);
                if (m.RelativeVirtualAddress == 0 || t.IsNested || t.GetGenericParameters().Count != 0 ||
                    m.Attributes.HasFlag(MethodAttributes.Static) == instances ||
                    instances && ReferenceName(md, t) == null ||
                    (m.Attributes & (MethodAttributes.SpecialName | MethodAttributes.Virtual | MethodAttributes.PinvokeImpl)) != 0 ||
                    name.IndexOfAny(['<','>','.']) >= 0 || m.GetParameters().Any(p =>
                        (md.GetParameter(p).Attributes & (ParameterAttributes.In | ParameterAttributes.Out)) != 0)) continue;
                var sig = md.GetBlobReader(m.Signature);
                if (sig.ReadSignatureHeader().RawValue != (instances ? 0x20 : 0)) continue;
                int count = sig.ReadCompressedInteger();
                if (Value(md, ref sig, result: true) is not { } result) continue;
                var args = new List<string>();
                if (instances) args.Add(FullName(md, t));
                for (int i = 0; i < count; i++)
                {
                    if (Value(md, ref sig, result: false) is not { } parameter) break;
                    args.Add(parameter);
                }
                if (args.Count != count + (instances ? 1 : 0) || sig.RemainingBytes != 0 || !instances && args.All(p => p is "int" or "ref int")) continue;

                total++;
                string key = FullName(md, t) + "." + name;
                var body = pe.GetMethodBody(m.RelativeVirtualAddress);
                int token = MetadataTokens.GetToken(handle);
                string exact = key + (instances ? "(this " : "(") + string.Join(",", args) + ")";
                if (dispatch != null)
                {
                    dispatch(path, token, exact, args[0], body, session, pair);
                    continue;
                }
                if (bindings) targets[(int)Classify(md, body)]++;
                string il = Convert.ToHexString(body.GetILContent().AsSpan());
                var summary = session.AnalyzeHeap(bindings ? exact : key);
                string extra = "";
                if (bindings)
                {
                    var binding = session.BindHeapMethod(exact);
                    if (binding.Complete)
                    {
                        if (binding.DefinitionToken != token || binding.Version != version)
                            throw new InvalidOperationException("Wrong method selection: " + exact);
                        selected++;
                    }
                    else if (summary.Complete) throw new InvalidOperationException("Unbound translation: " + exact);
                    // Keep the unqualified and conditional paths separate. Count
                    // only actual additional results that require the premise.
                    var assumed = !instances && !summary.Complete && t.GetMethods().Any(id =>
                        md.StringComparer.Equals(md.GetMethodDefinition(id).Name, ".cctor"))
                        ? session.AnalyzeHeapAfterInitialization(exact) : null;
                    if (assumed?.Complete == true)
                    {
                        if (assumed.DefinitionToken != token || assumed.RequiredInitialization is not { } obligation ||
                            obligation.TypeName != FullName(md, t) || obligation.Version != version ||
                            obligation.AssemblyIdentity != binding.AssemblyIdentity || assumed.ResultType != result ||
                            !assumed.Parameters.SequenceEqual(args) || session.AnalyzeHeap(exact).Complete)
                            throw new InvalidOperationException("Incorrect initialization obligation: " + exact);
                        // Null is valid for these signatures, including
                        // parameters whose declaration is abstract.
                        var sample = assumed.Evaluate(new HeapState(), args.Select(_ => HeapValue.Null).ToArray());
                        bool matches = (token, key, il) switch
                        {
                            (0x060018AB, "Microsoft.CodeAnalysis.WellKnownAttributeData.Seal", "2A") or
                            (0x06002C4A, "Microsoft.CodeAnalysis.CSharp.LocalRewriter.AssertPlaceholderReplacement", "2A") =>
                                sample.Outcome == HeapOutcome.Returned && sample.ReturnValue == null &&
                                sample.ReturnDependencies.IsEmpty,
                            (0x06002B72, "Microsoft.CodeAnalysis.CSharp.Instrumenter.InstrumentStatement", "032A") =>
                                sample.Outcome == HeapOutcome.Returned && sample.ReturnValue == HeapValue.Null &&
                                sample.ReturnDependencies.SequenceEqual([HeapLocation.Argument(1)]),
                            // ldfld or callvirt faults before any successful access.
                            (0x06000560, "Microsoft.CodeAnalysis.CSharp.Binder.TryGetContextualAttributeBinder", _) or
                            (0x0600078B, "Microsoft.CodeAnalysis.CSharp.DecisionDagBuilder.SkipAllTypeEvaluations", _) or
                            (0x0600078C or 0x0600078D, "Microsoft.CodeAnalysis.CSharp.DecisionDagBuilder.NotTypeEvaluationInput", _) =>
                                sample.Exception == nameof(NullReferenceException),
                            _ => false
                        };
                        if (!matches || !sample.Complete || !sample.Effects.IsEmpty)
                            throw new InvalidOperationException("Review the conditional SDK body: " + exact);
                        conditional++;
                    }
                    var baseline = summary.Complete ? summary :
                        prerequisites.Check(session, path, token, version, exact, il, assumed?.Complete == true);
                    var linked = pair == null ? baseline : images.Check(pair, token, version, exact, body, baseline);
                    if (linked.Complete) pathsRead.Check(path, linked);
                    var subject = summary.Complete ? summary : assumed;
                    if (subject?.Complete == true)
                    {
                        var effects = subject.AnalyzeEffects();
                        if (effects.RequiredInitialization != subject.RequiredInitialization)
                            throw new InvalidOperationException("Missing initialization evidence: " + exact);
                        Console.Error.WriteLine($"effects\t{path}\t{token:X8}\t{exact}\t" +
                            $"{(summary.Complete ? "default" : "initialized")}\t{effects.NoExternalRead}\t" +
                            $"{effects.NoExternalWrite}\t{effects.NoEscape}\t{effects.Work}\t{effects.Reason}");
                    }
                    extra = "\t" + (binding.Reason ?? token.ToString("X8")) + "\t" +
                        (assumed == null ? "-" : assumed.Reason ?? "complete");
                }
                Console.WriteLine(string.Join('\t', path, MetadataTokens.GetToken(handle).ToString("X8"),
                    m.Attributes & MethodAttributes.MemberAccessMask, key, result, string.Join(",", args),
                    summary.Reason ?? "complete", il) + extra);
                if (summary.Complete)
                {
                    if (summary.IsInstance != instances || summary.Method != exact || summary.DefinitionToken != token || summary.RequiredInitialization != null ||
                        summary.ResultType != result || !summary.Parameters.SequenceEqual(args) ||
                        summary.Model != HeapModel.ImplementationIL ||
                        !summary.Dependencies.Any(d => d.Method == exact && d.Version == version && d.Kind == EvidenceKind.IL))
                        throw new InvalidOperationException("Signature or evidence mismatch: " + key);
                    complete++;
                    if (instances && InstanceSdkChecks.Check(summary)) replayed++;
                    if (instances && !args.Contains("ref int"))
                    {
                        var actual = args.Select(p => p == "int" ? HeapValue.Int(0) : HeapValue.Null).ToArray();
                        if (summary.Evaluate(new(), actual) is not
                            { Exception: nameof(NullReferenceException), Effects.IsEmpty: true, Allocated.IsEmpty: true })
                            throw new InvalidOperationException("Expected a checked instance entry: " + exact);
                        nullChecks++;
                    }
                    if (il == "2A")
                    {
                        if (!instances) CheckEmpty(summary);
                        empty++;
                    }
                    if (!instances && key == Factory + ".Get")
                    {
                        CheckFactory(summary, pe, md, handle, il);
                        checkedFactory = true;
                    }
                }
                else
                {
                    string reason = summary.Reason!.Split(": ").Last();
                    if (reason.StartsWith("type initializer on ", StringComparison.Ordinal)) reason = "type initializer";
                    if (reason.StartsWith("unsupported class ", StringComparison.Ordinal)) reason = "unsupported class";
                    if (reason.StartsWith("unsupported heap type ", StringComparison.Ordinal)) reason = "unsupported heap type";
                    reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
                }
            }
        }
        // Hash the seven ordered path, MethodDef count and image SHA-256 lines (UTF-8, LF).
        if (Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest.ToString()))) !=
            "661367474563f186845b3f06c053986263266da7e80f72354ea266f8bd6fccd8")
            throw new InvalidOperationException("Review SDK 10.0.405 images");
        if (dispatch != null) return;
        if (getters != null) { getters.Report(); return; }
        foreach (var (reason, count) in reasons) Console.Error.WriteLine($"{reason}\t{count}");
        Console.Error.WriteLine($"candidates={total}\tcomplete={complete}\tret-only-complete={empty}");
        if (bindings) Console.Error.WriteLine($"bound={selected}\tadditional-after-initialization={conditional}");
        if (instances) Console.Error.WriteLine($"null-checked={nullChecks}");
        if (bindings)
            foreach (var group in Enum.GetValues<Targets>())
                Console.Error.WriteLine($"callvirt-{group}\t{targets[(int)group]}");
        if (bindings) prerequisites.Report(instances);
        if (bindings) images.Report(instances);
        if (bindings) pathsRead.Report(instances);
        if (instances && ((total, selected, complete, empty, nullChecks, replayed) != (2973, 2973, 41, 24, 41, 7) ||
                !targets.SequenceEqual([1027, 419, 32, 621, 874])) ||
            (!instances && (!checkedFactory || (total, complete, empty) != (766, 8, 5) ||
                bindings && ((selected, conditional) != (766, 7) || !targets.SequenceEqual([366, 152, 9, 127, 112])))))
            throw new InvalidOperationException("Review SDK 10.0.405 images and heap coverage");
    }

    private static string FullName(MetadataReader md, TypeDefinition t) =>
        t.Namespace.IsNil ? md.GetString(t.Name) : md.GetString(t.Namespace) + "." + md.GetString(t.Name);

    private static string? Value(MetadataReader md, ref BlobReader sig, bool result)
    {
        byte tag = sig.ReadByte();
        if (tag == (byte)SignatureTypeCode.Void && result) return "void";
        if (tag == (byte)SignatureTypeCode.Int32) return "int";
        if (tag == (byte)SignatureTypeCode.ByReference && !result)
            return sig.ReadByte() == (byte)SignatureTypeCode.Int32 ? "ref int" : null;
        if (tag == (byte)SignatureTypeCode.SZArray)
            return sig.ReadByte() == (byte)SignatureTypeCode.Int32 ? "int[]" : null;
        if (tag != (byte)SignatureTypeKind.Class) return null;
        var handle = sig.ReadTypeHandle();
        if (handle.Kind != HandleKind.TypeDefinition || handle.IsNil) return null;
        return ReferenceName(md, md.GetTypeDefinition((TypeDefinitionHandle)handle));
    }

    internal static string? ReferenceName(MetadataReader md, TypeDefinition type)
    {
        if (type.IsNested || type.GetGenericParameters().Count != 0 ||
            type.Attributes.HasFlag(TypeAttributes.Interface)) return null;
        if (type.BaseType.Kind == HandleKind.TypeReference)
        {
            var parent = md.GetTypeReference((TypeReferenceHandle)type.BaseType);
            if (md.StringComparer.Equals(parent.Namespace, "System") &&
                md.GetString(parent.Name) is "MulticastDelegate" or "Delegate" or "Enum" or "ValueType") return null;
        }
        return FullName(md, type);
    }

    // A single ret in a void body cannot read its argument or change the frame.
    private static void CheckEmpty(HeapSummary summary)
    {
        if (summary.ResultType != "void" || summary.Parameters is not ["Microsoft.CodeAnalysis.CSharp.BoundNode"])
            throw new InvalidOperationException("Review ret-only fixture: " + summary.Method);
        var answer = summary.Evaluate(new HeapState().Array(1, 17, 23), HeapValue.Null);
        if (answer.Outcome != HeapOutcome.Returned || answer.ReturnValue != null ||
            !answer.Effects.IsEmpty || !answer.Allocated.IsEmpty || !answer.Escaped.IsEmpty ||
            !answer.ReturnDependencies.IsEmpty || !answer.ControlDependencies.IsEmpty ||
            answer.After.Element(1, 0) != 17 || answer.After.Element(1, 1) != 23)
            throw new InvalidOperationException("Expected a void identity transformer: " + summary.Method);
    }

    // Inspect the SDK bytes independently of the analyzer. Get forwards one
    // reference to a private constructor. After calling Object::.ctor it stores
    // that reference in the readonly backing field and returns.
    private static void CheckFactory(HeapSummary summary, PEReader pe, MetadataReader md,
        MethodDefinitionHandle handle, string il)
    {
        const string collection = "Microsoft.Build.Evaluation.ProjectCollection";
        const string slot = "<Collection>k__BackingField";
        var ctor = md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(0x672));
        var parent = md.GetMemberReference(MetadataTokens.MemberReferenceHandle(0x156));
        var field = md.GetFieldDefinition(MetadataTokens.FieldDefinitionHandle(0x16b));
        if (MetadataTokens.GetToken(handle) != 0x06000673 || il != "0273720600062A" ||
            summary.Parameters is not [collection] || summary.ResultType != Factory ||
            ctor.GetDeclaringType() != md.GetMethodDefinition(handle).GetDeclaringType() ||
            md.GetString(ctor.Name) != ".ctor" || Convert.ToHexString(md.GetBlobBytes(ctor.Signature)) != "20010112840C" ||
            Convert.ToHexString(pe.GetMethodBody(ctor.RelativeVirtualAddress).GetILContent().AsSpan()) !=
                "02285601000A02037D6B0100042A" ||
            md.GetString(parent.Name) != ".ctor" || parent.Parent.Kind != HandleKind.TypeReference ||
            field.GetDeclaringType() != ctor.GetDeclaringType() || md.GetString(field.Name) != slot ||
            field.Attributes != (FieldAttributes.Private | FieldAttributes.InitOnly) ||
            Convert.ToHexString(md.GetBlobBytes(field.Signature)) != "0612840C")
            throw new InvalidOperationException("Review the MSBuild constructor fixture");
        var type = md.GetTypeReference((TypeReferenceHandle)parent.Parent);
        if (md.GetString(type.Namespace) != "System" || md.GetString(type.Name) != "Object" ||
            Convert.ToHexString(md.GetBlobBytes(parent.Signature)) != "200001")
            throw new InvalidOperationException("Review the MSBuild base constructor");

        HeapResult Apply(HeapState state, HeapValue argument)
        {
            var result = summary.Evaluate(state, argument);
            if (result.Outcome != HeapOutcome.Returned || result.Allocated is not [var fresh] ||
                result.ReturnValue != HeapValue.Ref(fresh) || result.Escaped is not [var escaped] || escaped != fresh ||
                result.After.Field(fresh, slot) != argument ||
                result.Effects is not [{ Write: true, External: false } write] ||
                write.Site != Factory + "..ctor [06000672] IL_0008" || write.Location != HeapLocation.Field(fresh, slot) ||
                write.Value != argument || !write.DataDependencies.SequenceEqual([HeapLocation.Argument(0)]))
                throw new InvalidOperationException("Expected one constructor write from the supplied collection");
            return result;
        }

        var input = new HeapState().Object(1, collection);
        var first = Apply(input, HeapValue.Ref(1));
        var second = Apply(first.After, HeapValue.Ref(1));
        if (first.ReturnValue == second.ReturnValue || first.ReturnValue == HeapValue.Ref(1) ||
            second.After.Field(first.Allocated[0], slot) != HeapValue.Ref(1))
            throw new InvalidOperationException("Expected fresh factories sharing one collection");
        Apply(input, HeapValue.Null);
    }
}
