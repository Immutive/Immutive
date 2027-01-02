using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;

if (args is [var sdkRoot, "--storage-holdout" or "--storage-families", var mode])
{
    var folder = Path.GetFullPath(sdkRoot);
    var images = args[1] == "--storage-holdout" ? StorageHoldout.Images(folder) : StorageHoldout.Families(folder);
    switch (mode)
    {
        case "routes": StorageRoutes.Report(images); break;
        case "returns": StorageRoutes.Report(images, returns: true); break;
        case "fields": StorageFieldPrefixes.Report(images); break;
        case "origins": StorageOrigins.Report(images); break;
        case "signatures": StorageEntries.Signatures(images); break;
        case "prefix-data": StorageEntries.Signatures(images, prefixes: true); break;
        case "entries": StorageEntries.Report(images); break;
        case "leaves": StorageLeaves.Report(images); break;
        case "witness" or "demand":
            StorageCalibration.Report(images, refine: true, demand: mode == "demand");
            break;
        default: throw new ArgumentException("Choose fields, origins, entries, leaves, witness, demand, routes, returns, signatures or prefix-data");
    }
    return;
}

if (args is [var validationSdk, "--storage-validation"])
{
    StorageCalibration.Validate(Path.GetFullPath(validationSdk));
    return;
}
if (args is [var storageRoot, "--storage-demand" or "--storage-calibration" or "--storage-witness" or
    "--storage-demand-witness" or "--storage-entries" or "--storage-leaves" or "--storage-field-prefixes" or
    "--storage-signatures" or "--storage-prefix-data" or "--storage-origins" or "--storage-routes" or "--storage-returns",
    var storageRefs, var storageSdk])
{
    OssSurvey.RunMathNet(storageRoot, storageRefs, args[1], Path.GetFullPath(storageSdk));
    return;
}
if (args is [var sources, "--mathnet" or "--mathnet-edits" or "--mathnet-getters", var references])
{
    OssSurvey.RunMathNet(sources, references, args[1]);
    return;
}
if (args is [var root, "--sources"])
{
    OssSurvey.Run(root);
    return;
}
if (args is [var sourceRoot, "--sources", var project])
{
    OssSurvey.Run(sourceRoot, project);
    return;
}

// Inspect trusted SDK files as data. Never load an input assembly or invoke target methods.
if (args is [var slotsSdk, "--heap-slots"])
{
    HeapSlotScope.Report(Path.GetFullPath(slotsSdk));
    return;
}
if (args is not ([_] or [_, "--reuse" or "--words" or "--word-scope" or "--termination" or "--predicates" or "--heap" or "--heap-bindings" or "--heap-instances" or "--heap-getters" or "--heap-dispatch" or "--heap-prefix" or "--heap-sequence" or "--storage-effects" or "--storage-composition"]))
    throw new ArgumentException("Supply the .NET SDK 10.0.405 directory and optionally --reuse, --words, --word-scope, --termination, --predicates, --heap, --heap-bindings, --heap-instances, --heap-getters, --heap-dispatch, --heap-prefix, --heap-sequence, --heap-slots, --storage-effects or --storage-composition");
var reuse = args is [_, "--reuse"] ? new Reanalysis() : null;
var words = args is [_, "--words"] ? new WordCosts() : null;
string sdk = Path.GetFullPath(args[0]);
string[] paths = [
    "Roslyn/bincore/Microsoft.CodeAnalysis.dll", "DotnetTools/dotnet-format/Microsoft.CodeAnalysis.dll",
    "Roslyn/bincore/Microsoft.CodeAnalysis.CSharp.dll", "DotnetTools/dotnet-format/Microsoft.CodeAnalysis.CSharp.dll",
    "Microsoft.Build.dll", "DotnetTools/dotnet-format/Microsoft.Build.dll",
    "Spectre.Console.dll", "DotnetTools/dotnet-watch/10.0.405/tools/net10.0/any/Spectre.Console.dll",
    "NuGet.Packaging.dll", "Sdks/Microsoft.NET.Sdk/tools/net472/NuGet.Packaging.dll",
    "NuGet.Protocol.dll", "Sdks/Microsoft.NET.Sdk/tools/net472/NuGet.Protocol.dll",
    "Newtonsoft.Json.dll", "Sdks/Microsoft.NET.Sdk/tools/net472/Newtonsoft.Json.dll",
];
if (args is [_, "--storage-composition"])
{
    StorageCompositionScope.Report(sdk, paths);
    return;
}
if (args is [_, "--storage-effects"])
{
    StorageScope.Report(sdk, paths);
    return;
}
if (args is [_, "--heap-dispatch" or "--heap-prefix" or "--heap-sequence"])
{
    HeapDispatchScope.Report(sdk, paths, prefix: args[1] == "--heap-prefix", sequence: args[1] == "--heap-sequence");
    return;
}
if (args is [_, "--heap" or "--heap-bindings" or "--heap-instances" or "--heap-getters"])
{
    HeapScope.Report(sdk, paths, args[1] != "--heap", args[1] == "--heap-instances",
        args[1] == "--heap-getters" ? new HeapGetterScope() : null);
    return;
}
if (args is [_, "--word-scope" or "--termination" or "--predicates"])
{
    WordScope.Report(sdk, paths, args[1] == "--termination" ? new TerminationCosts() : null, args[1] == "--predicates");
    return;
}
int maskCases = 0, clampCases = 0, exactCases = 0;
int[] values = [int.MinValue, int.MinValue + 1, -1, 0, 1, int.MaxValue - 1, int.MaxValue];
var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
void Record(string analysis, string? reason)
{
    if (reason is null) return;
    string category = reason.Split(": ").Last();
    if (category.StartsWith("unsupported IL opcode ", StringComparison.Ordinal)) category = "unsupported IL opcode";
    string key = analysis + "\t" + category;
    reasons[key] = reasons.GetValueOrDefault(key) + 1;
}
static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}
Console.WriteLine("image\tversion\tsha256\tformat\tmethods\tcandidates\tpublic\tprivate\tnormal\taffine\tboth");
Console.Error.WriteLine("image\ttoken\tvisibility\tkey\tshape\tnormal\taffine\til");
foreach (var path in paths)
{
    byte[] image = File.ReadAllBytes(Path.Combine(sdk, path));
    using var pe = new PEReader(new MemoryStream(image, writable: false));
    var md = pe.GetMetadataReader();
    var header = pe.PEHeaders.CorHeader!;
    string format = header.ManagedNativeHeaderDirectory.Size != 0 ? "native-header" :
        header.Flags.HasFlag(CorFlags.ILOnly) ? "IL" : "mixed";
    if (format == "native-header")
    {
        var rva = header.ManagedNativeHeaderDirectory.RelativeVirtualAddress;
        Check(pe.GetSectionData(rva).GetReader(0, 4).ReadUInt32() == 0x00525452, path); // RTR\0
    }
    var selectors = new List<string>();
    int candidates = 0, pub = 0, priv = 0, normal = 0, affine = 0, both = 0;
    // Separate sessions keep either API from warming the other one's body cache.
    var s = new AnalysisSession(implementation: image, options: AnalysisOptions.Offline);
    var a = new AnalysisSession(implementation: image, options: AnalysisOptions.Offline);
    foreach (var h in md.MethodDefinitions)
    {
        var m = md.GetMethodDefinition(h);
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
        if (sig.ReadSignatureTypeCode() != SignatureTypeCode.Int32) continue;
        string shape = "";
        for (int i = 0; i < n; i++)
        {
            var kind = sig.ReadSignatureTypeCode();
            bool byref = kind == SignatureTypeCode.ByReference;
            if ((byref ? sig.ReadSignatureTypeCode() : kind) != SignatureTypeCode.Int32) break;
            shape += byref ? "r" : "v";
        }
        if (shape.Length != n || sig.RemainingBytes != 0) continue;
        string key = (t.Namespace.IsNil ? "" : md.GetString(t.Namespace) + ".") + md.GetString(t.Name) + "." + name;
        var access = m.Attributes & MethodAttributes.MemberAccessMask;
        candidates++;
        if (access == MethodAttributes.Public) pub++;
        if (access == MethodAttributes.Private) priv++;
        string selector = key + "(" + string.Join(",", shape.Select(c => c == 'r' ? "ref int" : "int")) + ")";
        if (reuse != null || words != null) selectors.Add(selector);
        var x = s.Analyze(key);
        var y = a.AnalyzeAffine(key);
        Record("Analyze", x.Reason);
        Record("AnalyzeAffine", y.Reason);
        if (format == "native-header")
            Check(x.Reason == "Expected a managed IL image" && y.Reason == x.Reason, path);
        if (x.Reason?.EndsWith(": overloaded method", StringComparison.Ordinal) == true)
        {
            var selected = s.Analyze(selector);
            var formula = a.AnalyzeAffine(selector);
            Console.Error.WriteLine($"# {selector}\t{selected.Reason ?? "complete"}\t{formula.Reason ?? "complete"}");
            if (key == "Roslyn.Utilities.Hash.Combine")
            {
                Check(!selected.Complete && formula.Complete && formula.Constant == 0 &&
                    formula.Coefficients.SequenceEqual([1, -1521134295]), selector);
                foreach (int first in values)
                foreach (int second in values)
                {
                    long expected = first - 1521134295L * second;
                    Check(formula.Evaluate([first, second]) == unchecked((int)expected), selector);
                }
                exactCases++;
            }
            else Check(!selected.Complete && !formula.Complete, "Review new coverage " + selector);
        }
        if (x.Complete) normal++;
        if (y.Complete) affine++;
        if (x.Complete && y.Complete) both++;
        string il = x.Complete || y.Complete
            ? Convert.ToHexString(pe.GetMethodBody(m.RelativeVirtualAddress).GetILContent().AsSpan()) : "";
        if (format == "IL" && key == "Microsoft.CodeAnalysis.Collections.Internal.SegmentedArrayHelper.CalculateOffsetMask")
        {
            // ldarg.0, ldc.i4.1, sub, ret. Modular subtraction, including Int32.MinValue.
            Check(il == "0217592A" && x.Complete && x.Exits.Length == 2 &&
                y.Complete && y.Constant == -1 && y.Coefficients.SequenceEqual([1]), path);
            maskCases++;
            foreach (int v in values)
            {
                int expected = v == int.MinValue ? int.MaxValue : v - 1;
                CheckResult(x, [v], expected);
                Check(y.Evaluate([v]) == expected, path);
            }
        }
        if (format == "IL" && key == "Spectre.Console.Int32Extensions.Clamp")
        {
            // Spectre.Console 0.54.0 tests the lower bound first, even when min > max.
            Check(il == "02033002032A02043202042A022A" && x.Complete && x.Exits.Length == 3 &&
                !y.Complete && y.Reason!.Contains("Greater", StringComparison.Ordinal), path);
            clampCases++;
            // With inverted bounds equality must choose lo, not hi.
            CheckResult(x, [1, 1, -1], 1);
            foreach (int v in values)
                foreach (int lo in values)
                    foreach (int hi in values)
                        CheckResult(x, [v, lo, hi], v <= lo ? lo : v >= hi ? hi : v);
        }
        string rx = x.Complete ? $"ok exits={x.Exits.Length} writes={x.ExternalWrites} overflow={x.Throws}" : x.Reason!;
        string ry = y.Complete ? $"ok c={y.Constant} a={string.Join(',', y.Coefficients)}" : y.Reason!;
        Console.Error.WriteLine($"{path}\t{MetadataTokens.GetToken(h):X8}\t{access}\t{key}\t{shape}\t{rx}\t{ry}\t{il}");
    }
    if (format == "IL") reuse?.Add(image, selectors);
    if (format == "IL") words?.Add(image, selectors);
    Console.WriteLine(string.Join('\t', path, md.GetAssemblyDefinition().Version, Convert.ToHexStringLower(SHA256.HashData(image)), format,
        md.MethodDefinitions.Count, candidates, pub, priv, normal, affine, both));
}
Check(maskCases == 2 && clampCases == 1 && exactCases == 1, "Expected the SDK 10.0.405 Linux x64 fixtures");
Console.WriteLine("analysis\tunknown reason\tcount");
foreach (var entry in reasons) Console.WriteLine($"{entry.Key}\t{entry.Value}");

reuse?.Measure();
words?.Measure();

static void CheckResult(Summary summary, int[] inputs, int expected)
{
    var sample = summary.Evaluate(inputs);
    Check(sample.ReturnValue == expected && !sample.Overflow && sample.Reads.IsEmpty && sample.Writes.IsEmpty &&
        summary.ExternalReads == Frequency.Never && summary.ExternalWrites == Frequency.Never &&
        summary.Throws == Frequency.Never, summary.Method);
}
