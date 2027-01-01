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
    internal static void Report(string sdk, string[] paths)
    {
        var manifest = new StringBuilder();
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int total = 0, complete = 0, empty = 0;
        Console.WriteLine("image\ttoken\tvisibility\tkey\tresult\targuments\tstatus\til");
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
                var summary = session.AnalyzeHeap(key);
                string il = Convert.ToHexString(pe.GetMethodBody(m.RelativeVirtualAddress).GetILContent().AsSpan());
                Console.WriteLine(string.Join('\t', path, MetadataTokens.GetToken(handle).ToString("X8"),
                    m.Attributes & MethodAttributes.MemberAccessMask, key, result, string.Join(",", args),
                    summary.Reason ?? "complete", il));
                if (summary.Complete)
                {
                    if (summary.ResultType != result || !summary.Parameters.SequenceEqual(args) ||
                        summary.Model != HeapModel.ImplementationIL ||
                        !summary.Dependencies.Any(d => d.Method == key && d.Version == version && d.Kind == EvidenceKind.IL))
                        throw new InvalidOperationException("Signature or evidence mismatch: " + key);
                    complete++;
                    if (il == "2A")
                    {
                        CheckEmpty(summary);
                        empty++;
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
        // Hash the seven ordered path, MethodDef count and image SHA-256 lines (UTF-8, LF).
        if (Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest.ToString()))) !=
            "661367474563f186845b3f06c053986263266da7e80f72354ea266f8bd6fccd8" ||
            (total, complete, empty) != (766, 7, 5))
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
}
