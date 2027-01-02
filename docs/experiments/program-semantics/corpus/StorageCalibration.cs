using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

// Labels are computed once, before the analyzer sees the image. Each row retains
// both denominators: the entire cohort and the subset with an independent label.
internal static class StorageCalibration
{
    private const string Tools = "DotnetTools/dotnet-format/";
    private static readonly (string Path, string Digest)[] Calibration =
    [
        (Tools + "Humanizer.dll", "9edbed250efb817f7b46cf05ddc2578705c3eeaab7989606565092ecfa9cb358"),
        (Tools + "System.CommandLine.dll", "5d49eec70c6de5506920222866e9aed39df437c4e32df3004e4cb780be5e80d8"),
        (Tools + "Microsoft.Extensions.DependencyInjection.dll", "d577fb44131811af0567b530cbe10a71078a62bcb3142acc9edc1e309ec9e888")
    ];

    internal static void Report(byte[] math, string sdk)
    {
        CheckOracle();
        Console.WriteLine("group\timage\tlimit\ttoken\tproperty\ttruth\tbody-truth\trule\twhole\tbody\tcondition\treason\twork");
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
            Image("control", level.ToString(), StorageInputs.Emit(StorageInputs.Code, level));
        foreach (var (bytes, name) in StorageDemandScope.Images(math, sdk))
            Image("fixed", name, bytes);
        foreach (var input in Calibration)
        {
            var (bytes, name) = StorageDemandScope.Load(sdk, input);
            Image("calibration", name, bytes);
        }
    }

    private static void Image(string group, string name, byte[] bytes)
    {
        string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var pe = new PEReader(new MemoryStream(bytes, writable: false));
        var md = pe.GetMetadataReader();
        // Pinned implementations only. A module initializer or reference image
        // would invalidate the direct-entry labels for the whole image.
        if (md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1)).GetMethods().Any(h =>
                md.StringComparer.Equals(md.GetMethodDefinition(h).Name, ".cctor")) ||
            md.GetAssemblyDefinition().GetCustomAttributes().Any(h => ReferenceMarker(md, h)))
            throw new InvalidDataException($"Check implementation assumptions for {name}");

        var selected = new Dictionary<int, StorageTruth>();
        var witnesses = new Dictionary<int, StorageSite>();
        var controls = new HashSet<string>();
        foreach (var token in StorageDemandScope.Select(md))
        {
            var handle = (MethodDefinitionHandle)MetadataTokens.EntityHandle(token);
            var label = StorageOracle.Label(pe, md, handle);
            if (label.Offset is int offset)
                witnesses.Add(token, new(token, offset, label.Read == false ? StorageAccess.Read : StorageAccess.Write));
            if (group == "control")
            {
                string method = md.GetString(md.GetMethodDefinition(handle).Name);
                if (method is "Load" or "Open") continue; // Helpers in Cell
                if (!controls.Add(method)) throw new InvalidDataException($"Ambiguous control {method}");
                var expected = Control(method);
                if (Disagree(expected.Read, label.Read) || Disagree(expected.Write, label.Write) ||
                    Disagree(expected.BodyRead, label.BodyRead) || Disagree(expected.BodyWrite, label.BodyWrite))
                    throw new InvalidDataException($"Independent labels disagree at {name} {method}");
                label = expected;
            }
            selected.Add(token, label);
        }
        if (selected.Count == 0 || group == "control" && selected.Count != 31)
            throw new InvalidDataException($"Selection changed for {name}");
        Console.Error.WriteLine($"{group}\t{name}\t{selected.Count}");
        foreach (int limit in new[] { 256, 2000 })
        {
            var engine = new AnalysisSession(implementation: bytes);
            var options = new AnalysisOptions(limit);
            foreach (var (token, label) in selected)
            {
                var s = engine.AnalyzeStorageEffects(token, options);
                if (!s.RequiresInitializedEnvironment || s.DefinitionToken != token || s.Version != digest ||
                    s.Complete && (s.Work > limit || s.Dependencies.Any(d => d.Version != digest) ||
                        s.Gaps.Any(g => g.Version != digest) ||
                        witnesses.TryGetValue(token, out var witness) && !s.PossibleSites.Contains(witness)))
                    throw new InvalidDataException($"Check model, entry, budget or site at {name} {token:X8}");
                Row("read", label.Read, label.BodyRead, s.NoRead, s.NoReadInBody, s.NoReadAssumingNoGapReads);
                Row("write", label.Write, label.BodyWrite, s.NoWrite, s.NoWriteInBody, s.NoWriteAssumingNoGapWrites);

                void Row(string property, bool? truth, bool? bodyTruth, Verdict whole, Verdict body, Verdict conditional)
                {
                    if (whole == Refuted || body == Refuted || conditional == Refuted ||
                        whole == Proved && (truth == false || conditional != Proved || !s.Gaps.IsEmpty) ||
                        conditional == Proved && body != Proved ||
                        body == Proved && bodyTruth == false ||
                        !s.Complete && (whole != Unknown || body != Unknown || conditional != Unknown))
                        throw new InvalidDataException($"Check evidence for {name} {token:X8} {property}");
                    string reason = !s.Complete ? s.Reason == "Work limit" ? "budget" : "unsupported" :
                        whole == Proved ? "proved" : conditional == Unknown ?
                            s.Gaps.IsEmpty ? "site" : "site+gap" :
                            !s.Gaps.IsEmpty ? "gap" : throw new InvalidDataException("Unexplained outcome");
                    bool contract = s.Complete && !s.Gaps.IsEmpty && conditional == Proved;
                    Console.WriteLine($"{group}\t{name}\t{limit}\t{token:X8}\t{property}\t{Mark(truth)}\t{Mark(bodyTruth)}" +
                        $"\t{label.Rule}\t{whole}\t{body}\t{(contract ? 1 : 0)}\t{reason}\t{s.Work}");
                }
            }
        }
    }

    private static bool Disagree(bool? a, bool? b) => a.HasValue && b.HasValue && a != b;
    private static char Mark(bool? b) => b is null ? '?' : b.Value ? 'T' : 'F';

    // These are checks on the reference rules, outside the measured cohorts.
    private static void CheckOracle()
    {
        byte[] bytes = StorageInputs.Emit("""
            class Probe {
                int field;
                int Constant() => 0x286f7d7b;
                int Self() => field;
                int Other(Probe p) => p.field;
                int Length(int[] a) => a.Length;
                int First(int[] a) => a[0];
                int Next(int[] a) => a[1];
                void FirstStore(int[] a) => a[0] = 1;
                void MayFail(int x) { field = checked(x + 1); }
                int Nested() => Self();
            }
            """, OptimizationLevel.Release);
        using var pe = new PEReader(new MemoryStream(bytes, writable: false));
        var md = pe.GetMetadataReader();
        StorageTruth Label(string name) => StorageOracle.Label(pe, md, md.MethodDefinitions.Single(h =>
            md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name)));
        if (Label("Constant") is not { Read: true, Write: true } ||
            Label("Self") is not { Read: false, Offset: 1 } || Label("Other").Read != null ||
            Label("Length") is not { Read: false, Offset: 1 } ||
            Label("First") is not { Read: false, Offset: 2 } || Label("Next").Read != null ||
            Label("FirstStore") is not { Write: false, Offset: 3 } || Label("MayFail").Write != null ||
            Label("Nested") is not { Read: null, Write: null, BodyRead: true, BodyWrite: true })
            throw new InvalidDataException("Check independent example boundaries");
    }

    private static bool ReferenceMarker(MetadataReader md, CustomAttributeHandle h)
    {
        var ctor = md.GetCustomAttribute(h).Constructor;
        EntityHandle owner = ctor.Kind == HandleKind.MemberReference
            ? md.GetMemberReference((MemberReferenceHandle)ctor).Parent
            : md.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType();
        return owner.Kind switch
        {
            HandleKind.TypeReference => md.StringComparer.Equals(md.GetTypeReference((TypeReferenceHandle)owner).Name,
                "ReferenceAssemblyAttribute"),
            HandleKind.TypeDefinition => md.StringComparer.Equals(md.GetTypeDefinition((TypeDefinitionHandle)owner).Name,
                "ReferenceAssemblyAttribute"),
            _ => false
        };
    }

    // Hand-derived truths for the original inputs. A failed proof is not evidence
    // for a negative label. Do not use the regression's expected verdicts here.
    private static StorageTruth Control(string method) => method switch
    {
        "Local" or "Allocate" or "Pure" => new(true, true, true, true, method),
        "Get" or "Fetch" or "Length" or "At" or "Peek" => new(false, true, false, true, method),
        "Put" or "Save" or "Set" or "Poke" or "BeforeOverflow" => new(true, false, true, false, method),
        "FieldRef" or "ElementRef" => new(null, true, null, true, method),
        "Box" => new(null, null, null, null, method),
        "Invoke" or "BaseCall" => new(false, true, true, true, method),
        "Copy" or "Make" => new(true, false, true, true, method),
        "Loop" or "ReadFirst" or "WriteFirst" or "Bypass" => new(false, false, false, false, method),
        "Left" => new(false, false, false, true, method),
        "Right" or "After" or "Wrapped" or "Handler" => new(false, false, true, false, method),
        "Virtual" => new(false, null, true, true, method),
        "External" => new(null, null, true, true, method),
        _ => throw new InvalidDataException($"Missing label for {method}")
    };
}
