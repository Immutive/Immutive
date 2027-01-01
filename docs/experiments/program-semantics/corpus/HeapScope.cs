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

    internal static void Report(string sdk, string[] paths, bool bindings)
    {
        var manifest = new StringBuilder();
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int total = 0, complete = 0, empty = 0;
        int selected = 0, conditional = 0;
        bool checkedFactory = false;
        Console.WriteLine("image\ttoken\tvisibility\tkey\tresult\targuments\tstatus\til" +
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
            var session = new AnalysisSession(implementation: bytes, options: AnalysisOptions.Offline);
            foreach (var handle in md.MethodDefinitions)
            {
                var m = md.GetMethodDefinition(handle);
                var t = md.GetTypeDefinition(m.GetDeclaringType());
                string name = md.GetString(m.Name);
                if (m.RelativeVirtualAddress == 0 || t.IsNested || t.GetGenericParameters().Count != 0 ||
                    !m.Attributes.HasFlag(MethodAttributes.Static) ||
                    (m.Attributes & (MethodAttributes.SpecialName | MethodAttributes.Virtual | MethodAttributes.PinvokeImpl)) != 0 ||
                    name.IndexOfAny(['<','>','.']) >= 0 || m.GetParameters().Any(p =>
                        (md.GetParameter(p).Attributes & (ParameterAttributes.In | ParameterAttributes.Out)) != 0)) continue;
                var sig = md.GetBlobReader(m.Signature);
                if (sig.ReadSignatureHeader().RawValue != 0) continue;
                int count = sig.ReadCompressedInteger();
                if (Value(md, ref sig, result: true) is not { } result) continue;
                var args = new List<string>();
                for (int i = 0; i < count; i++)
                {
                    if (Value(md, ref sig, result: false) is not { } parameter) break;
                    args.Add(parameter);
                }
                if (args.Count != count || sig.RemainingBytes != 0 || args.All(p => p is "int" or "ref int")) continue;

                total++;
                string key = FullName(md, t) + "." + name;
                string il = Convert.ToHexString(pe.GetMethodBody(m.RelativeVirtualAddress).GetILContent().AsSpan());
                int token = MetadataTokens.GetToken(handle);
                string exact = key + "(" + string.Join(",", args) + ")";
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
                    var assumed = !summary.Complete && t.GetMethods().Any(id =>
                        md.StringComparer.Equals(md.GetMethodDefinition(id).Name, ".cctor"))
                        ? session.AnalyzeHeapAfterInitialization(exact) : null;
                    if (assumed?.Complete == true)
                    {
                        if (assumed.DefinitionToken != token || assumed.RequiredInitialization is not { } obligation ||
                            obligation.TypeName != FullName(md, t) || obligation.Version != version ||
                            obligation.AssemblyIdentity != binding.AssemblyIdentity || assumed.ResultType != result ||
                            !assumed.Parameters.SequenceEqual(args) || session.AnalyzeHeap(exact).Complete)
                            throw new InvalidOperationException("Incorrect initialization obligation: " + exact);
                        if (token != 0x060018AB || key != "Microsoft.CodeAnalysis.WellKnownAttributeData.Seal" ||
                            il != "2A" || assumed.Evaluate(new HeapState(), HeapValue.Null) is not
                                { Outcome: HeapOutcome.Returned, Effects.Length: 0, ReturnValue: null })
                            throw new InvalidOperationException("Review the conditional SDK body: " + exact);
                        conditional++;
                    }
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
                    if (summary.Method != exact || summary.DefinitionToken != token || summary.RequiredInitialization != null ||
                        summary.ResultType != result || !summary.Parameters.SequenceEqual(args) ||
                        summary.Model != HeapModel.ImplementationIL ||
                        !summary.Dependencies.Any(d => d.Method == exact && d.Version == version && d.Kind == EvidenceKind.IL))
                        throw new InvalidOperationException("Signature or evidence mismatch: " + key);
                    complete++;
                    if (il == "2A")
                    {
                        CheckEmpty(summary);
                        empty++;
                    }
                    if (key == Factory + ".Get")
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
                    reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
                }
            }
        }
        foreach (var (reason, count) in reasons) Console.Error.WriteLine($"{reason}\t{count}");
        Console.Error.WriteLine($"candidates={total}\tcomplete={complete}\tret-only-complete={empty}");
        if (bindings) Console.Error.WriteLine($"bound={selected}\tadditional-after-initialization={conditional}");
        // Hash the seven ordered path, MethodDef count and image SHA-256 lines (UTF-8, LF).
        if (Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest.ToString()))) !=
            "661367474563f186845b3f06c053986263266da7e80f72354ea266f8bd6fccd8" ||
            !checkedFactory || (total, complete, empty) != (766, 8, 5) ||
            bindings && (selected, conditional) != (766, 1))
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
        var type = md.GetTypeDefinition((TypeDefinitionHandle)handle);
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
