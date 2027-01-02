using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;

// A structural inventory. Never relax a check in the analyzer. OpCodes is
// the framework's constant table, not a type from an inspected PE image.
internal static class WordScope
{
    private static readonly Dictionary<ushort, OpCode> Instructions = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(op => unchecked((ushort)op.Value));

    // These features may overlap. A flag is about the bytes, not reachability.
    internal static string Inventory(BlobReader blob, Action<EntityHandle>? onCallvirt = null,
        Action<EntityHandle>? onCall = null, Action<OpCode>? onInstruction = null)
    {
        var features = new SortedSet<string>(StringComparer.Ordinal);
        while (blob.RemainingBytes > 0)
        {
            ushort value = blob.ReadByte();
            if (value == 0xfe) value = (ushort)(0xfe00 | blob.ReadByte());
            var op = Instructions[value];
            onInstruction?.Invoke(op);
            if (onCallvirt != null && op == OpCodes.Callvirt)
            {
                var operand = blob;
                onCallvirt(MetadataTokens.EntityHandle(operand.ReadInt32()));
            }
            if (op.OperandType == OperandType.InlineMethod)
            {
                features.Add("call");
                if (onCall != null && (op == OpCodes.Call || op == OpCodes.Callvirt))
                {
                    var operand = blob;
                    onCall(MetadataTokens.EntityHandle(operand.ReadInt32()));
                }
            }
            if (op.OperandType == OperandType.InlineField) features.Add("field");
            if (op.OperandType == OperandType.InlineString) features.Add("string");
            if (op.OperandType == OperandType.InlineType) features.Add("type");
            if (op.Name is "shl" or "shr" or "shr.un") features.Add("shift");
            if (op.Name is "div" or "div.un" or "rem" or "rem.un") features.Add("division");
            if (op.Name is "mul" or "mul.ovf" or "mul.ovf.un") features.Add("multiply");
            if (op.Name is "throw" or "rethrow") features.Add("throw");
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget:
                    if (blob.ReadSByte() < 0) features.Add("backward");
                    break;
                case OperandType.InlineBrTarget:
                    if (blob.ReadInt32() < 0) features.Add("backward");
                    break;
                case OperandType.InlineSwitch:
                    features.Add("switch");
                    int count = blob.ReadInt32();
                    for (int i = 0; i < count; i++)
                        if (blob.ReadInt32() < 0) features.Add("backward");
                    break;
                case OperandType.ShortInlineI or OperandType.ShortInlineVar: blob.ReadByte(); break;
                case OperandType.InlineVar: blob.ReadUInt16(); break;
                case OperandType.InlineI8 or OperandType.InlineR: blob.ReadUInt64(); break;
                case OperandType.InlineI or OperandType.InlineField or OperandType.InlineMethod or
                    OperandType.InlineSig or OperandType.InlineString or OperandType.InlineTok or
                    OperandType.InlineType or OperandType.ShortInlineR: blob.ReadUInt32(); break;
                default: throw new InvalidOperationException(op.Name);
            }
        }
        return string.Join(",", features);
    }

    internal static void Report(string sdk, string[] paths, TerminationCosts? costs, bool predicates)
    {
        var counts = new Dictionary<string, (int Candidates, int Ordinary, int Conditional)>();
        var conditionalKeys = new HashSet<string>(StringComparer.Ordinal);
        int images = 0, methods = 0, precise = 0, relaxed = 0, loops = 0;
        int checkedRules = 0, initializers = 0, limited = 0, unconditional = 0, completed = 0;
        if (predicates) Console.WriteLine("image\ttoken\tkind\tmethod\tfeatures\tinitializer\tordinary\tlow\tresult\twork\ttrue\tfalse\toverflow\til");
        else if (costs == null) Console.WriteLine("image\ttoken\tkind\tmethod\tinitializer\thandlers\tfeatures\tresult\tafter_initialization\til");
        foreach (string path in paths)
        {
            var bytes = File.ReadAllBytes(Path.Combine(sdk, path));
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var header = pe.PEHeaders.CorHeader!;
            if (header.ManagedNativeHeaderDirectory.Size != 0 || !header.Flags.HasFlag(CorFlags.ILOnly)) continue;
            var md = pe.GetMetadataReader();
            var unary = new List<string>();
            images++;
            methods += md.MethodDefinitions.Count;
            var session = new AnalysisSession(implementation: bytes);
            var low = predicates ? new AnalysisSession(implementation: bytes, options: new(2_000)) : null;
            string version = Convert.ToHexStringLower(SHA256.HashData(bytes));
            string identity = md.GetAssemblyDefinition().GetAssemblyName().FullName;
            Console.Error.WriteLine($"{path}\t{md.MethodDefinitions.Count}\t{version}");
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
                int n = sig.ReadCompressedInteger();
                var kind = sig.ReadSignatureTypeCode();
                if (predicates)
                {
                    if (n != 1 || kind != SignatureTypeCode.Boolean) continue;
                    kind = sig.ReadSignatureTypeCode();
                    if (sig.RemainingBytes != 0) continue;
                }
                string? type = kind switch
                {
                    SignatureTypeCode.Int32 => "int", SignatureTypeCode.UInt32 => "uint",
                    SignatureTypeCode.Int64 => "long", SignatureTypeCode.UInt64 => "ulong", _ => null
                };
                if (type == null) continue;
                var args = new List<string>();
                if (predicates) args.Add(type);
                for (int i = args.Count; i < n; i++)
                {
                    var code = sig.ReadSignatureTypeCode();
                    bool byRef = code == SignatureTypeCode.ByReference;
                    if ((byRef ? sig.ReadSignatureTypeCode() : code) != kind) break;
                    args.Add(byRef ? "ref " + type : type);
                }
                if (args.Count != n || sig.RemainingBytes != 0) continue;
                string key = (t.Namespace.IsNil ? "" : md.GetString(t.Namespace) + ".") + md.GetString(t.Name) +
                    "." + name + "(" + string.Join(",", args) + ")";
                if (low != null)
                {
                    bool hasInitializer = t.GetMethods().Any(h => md.StringComparer.Equals(md.GetMethodDefinition(h).Name, ".cctor"));
                    var ordinary = session.AnalyzePredicate(key);
                    var lowOrdinary = low.AnalyzePredicate(key);
                    var small = hasInitializer ? low.AnalyzePredicateAfterInitialization(key) : lowOrdinary;
                    var full = hasInitializer ? session.AnalyzePredicateAfterInitialization(key) : ordinary;
                    if (hasInitializer && (ordinary.Complete || lowOrdinary.Complete ||
                        session.AnalyzePredicate(key).Complete || low.AnalyzePredicate(key).Complete))
                        throw new InvalidOperationException("Missed initializer for " + key);
                    checkedRules++;
                    if (hasInitializer) initializers++;
                    if (ordinary.Complete) unconditional++;
                    if (small.Complete) limited++;
                    if (full.Complete) completed++;
                    var outcomes = Enum.GetValues<PredicateOutcome>();
                    TypeInitialization? premise = hasInitializer ? new(identity, key[..key.LastIndexOf('.')], version) : null;
                    foreach (var s in new[] { small, full })
                        if (s.Complete && (s.RequiredInitialization != premise ||
                            outcomes.Any(o => s.Condition(o).RequiredInitialization != premise)))
                            throw new InvalidOperationException("Wrong premise for " + key);
                    var code = pe.GetMethodBody(m.RelativeVirtualAddress);
                    if (small.Complete && (!full.Complete || outcomes.Any(o =>
                        small.Count(o) != full.Count(o) || small.Condition(o).Root != full.Condition(o).Root ||
                        !small.Condition(o).Nodes.SequenceEqual(full.Condition(o).Nodes))))
                        throw new InvalidOperationException("Conflicting results for " + key);
                    string sizes = full.Complete ? string.Join('\t', outcomes.Select(full.Count)) : "-\t-\t-";
                    Console.WriteLine(string.Join('\t', path, MetadataTokens.GetToken(handle).ToString("X8"), type, key,
                        Inventory(code.GetILReader()), hasInitializer, ordinary.Reason ?? "complete",
                        small.Reason ?? "complete", full.Reason ?? "complete",
                        full.Work, sizes, Convert.ToHexString(code.GetILContent().AsSpan())));
                    continue;
                }
                if (costs != null)
                {
                    if (type == "int" && args is ["int"]) unary.Add(key);
                    continue;
                }
                var result = session.AnalyzeWords(key);
                var body = pe.GetMethodBody(m.RelativeVirtualAddress);
                string il = Convert.ToHexString(body.GetILContent().AsSpan());
                if (key == "Microsoft.CodeAnalysis.Collections.Internal.SegmentedArrayHelper.CalculateSegmentShift(int)")
                {
                    // A negative value stays negative under arithmetic right shift. The counter wraps.
                    if (il != "160A2B040617580A0217632510002DF4062A" ||
                        result.Reason?.EndsWith(": backward branch", StringComparison.Ordinal) != true)
                        throw new InvalidOperationException("Review termination of " + key);
                    loops++;
                }
                bool init = t.GetMethods().Any(h => md.StringComparer.Equals(md.GetMethodDefinition(h).Name, ".cctor"));
                string timing = !init ? "none" : t.Attributes.HasFlag(TypeAttributes.BeforeFieldInit) ? "relaxed" : "precise";
                var totals = counts.GetValueOrDefault(type);
                totals.Candidates++;
                if (result.Complete) totals.Ordinary++;
                string conditional = "-";
                if (init)
                {
                    if (timing == "relaxed") relaxed++; else precise++;
                    var leaf = session.AnalyzeWordsAfterInitialization(key);
                    conditional = leaf.Reason ?? "conditional";
                    if (result.Complete || session.AnalyzeWords(key).Complete)
                        throw new InvalidOperationException("Ordinary analysis admitted an initializer");
                    if (leaf.Complete)
                    {
                        totals.Conditional++;
                        if (!conditionalKeys.Add(key)) throw new InvalidOperationException("Duplicate fixture " + key);
                        InitializedChecks.Check(key, il, leaf, new(identity, key[..key.LastIndexOf('.')], version));
                    }
                }
                counts[type] = totals;
                Console.WriteLine(string.Join('\t', path, MetadataTokens.GetToken(handle).ToString("X8"), type, key,
                    timing, body.ExceptionRegions.Length, Inventory(body.GetILReader()), result.Reason ?? "complete", conditional, il));
            }
            costs?.Add(bytes, unary);
        }
        if (images != 7 || methods != 95601) throw new InvalidOperationException("Review SDK images");
        if (costs != null)
        {
            costs.Measure();
            return;
        }
        if (predicates)
        {
            if ((checkedRules, initializers, limited, unconditional, completed) != (15, 10, 5, 4, 8))
                throw new InvalidOperationException("Review predicate coverage");
            return;
        }
        if (precise != 1 || relaxed != 29 || loops != 2 ||
            counts["int"] != (48, 8, 13) || counts["uint"] != (1, 1, 0) ||
            counts["long"] != (6, 0, 2) || counts["ulong"] != (3, 0, 0))
            throw new InvalidOperationException("Review SDK 10.0.405 fixtures and changed coverage");
    }
}
