using System.Diagnostics;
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

    private static readonly (string Path, string Digest)[] Validation =
    [
        (Tools + "Microsoft.Extensions.FileSystemGlobbing.dll", "bab2a48d8355f697e03ca00e011304baaf7ad91fe405e073c98190728e1bf03b"),
        (Tools + "Microsoft.Extensions.Logging.dll", "52cea616952a51ba807b08a571a9944deb0913302cc0c7dcb92c92617f9c1fac"),
        (Tools + "Microsoft.NET.StringTools.dll", "5ddd89a55fc18325382723d470c8209d9e54521e48aed5739bb9e0b1b361a7c5"),
        ("NuGet.Versioning.dll", "d6877eda4fe175476170abfb5a62d01b9d41f1ef070cf897807b26a9628e4096")
    ];

    private static void Header(bool refine, bool demand = false)
    {
        CheckOracle();
        Console.WriteLine("group\timage\tlimit\ttoken\tproperty\ttruth\tbody-truth\trule\twhole\tbody\tcondition\treason\twork" +
            (refine ? "\tresult\toffset\tmatched\textra\tsearch" : "") + (demand ? "\tcuts" : ""));
    }

    internal static void Validate(string sdk)
    {
        Header(true);
        foreach (var input in Validation)
        {
            var (bytes, name) = StorageDemandScope.Load(sdk, input);
            Image("validation", name, bytes, true);
        }
    }

    internal static void ReportImages(string[] inputs, bool stored, bool demand)
    {
        if (inputs.Length == 0 || inputs.Length % 3 != 0)
            throw new ArgumentException("Expected one or more groups of <cohort> <image> <sha256>");
        Header(true, demand);
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
            Image("control", level.ToString(), StorageInputs.Emit(StorageInputs.Code, level), true, demand, stored);
        for (int i = 0; i < inputs.Length; i += 3)
        {
            var (bytes, name) = StorageDemandScope.Load("", (inputs[i + 1], inputs[i + 2]));
            Image(inputs[i], name, bytes, true, demand, stored);
        }
    }

    internal static void Report(byte[] math, string sdk, bool refine, bool demand)
    {
        Header(refine, demand);
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
            Image("control", level.ToString(), StorageInputs.Emit(StorageInputs.Code, level), refine, demand);
        foreach (var (group, name, bytes) in KnownImages(math, sdk))
            Image(group, name, bytes, refine, demand);
    }

    internal static IEnumerable<(string Group, string Name, byte[] Bytes)> KnownImages(byte[] math, string sdk)
    {
        foreach (var (bytes, name) in StorageDemandScope.Images(math, sdk))
            yield return ("fixed", name, bytes);
        foreach (var input in Calibration)
        {
            var (bytes, name) = StorageDemandScope.Load(sdk, input);
            yield return ("calibration", name, bytes);
        }
    }

    internal static void CheckImplementation(MetadataReader md, string name)
    {
        // Pinned implementations only. A module initializer or reference image
        // would invalidate the direct-entry labels for the whole image.
        if (md.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(1)).GetMethods().Any(h =>
                md.StringComparer.Equals(md.GetMethodDefinition(h).Name, ".cctor")) ||
            md.GetAssemblyDefinition().GetCustomAttributes().Any(h => ReferenceMarker(md, h)))
            throw new InvalidDataException($"Check implementation assumptions for {name}");
    }

    private static void Image(string group, string name, byte[] bytes, bool refine, bool demand = false, bool stored = false)
    {
        string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var pe = new PEReader(new MemoryStream(bytes, writable: false));
        var md = pe.GetMetadataReader();
        CheckImplementation(md, name);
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
            var engine = stored ? null : new AnalysisSession(implementation: bytes);
            var cil = stored ? new StoredILSession(bytes) : null;
            var model = stored ? StorageCodeModel.StoredIL : StorageCodeModel.ImplementationIL;
            var options = new AnalysisOptions(limit);
            long ticks = 0, allocated = 0;
            foreach (var (token, label) in selected)
            {
                var s = cil != null
                    ? demand ? cil.AnalyzeStorageAbsence(token, options) : cil.AnalyzeStorageEffects(token, options)
                    : demand ? engine!.AnalyzeStorageAbsence(token, options) : engine!.AnalyzeStorageEffects(token, options);
                string cuts = demand ? $"\t{(s.Complete ? s.Gaps.Count(g => g.Kind == StorageGapKind.UnexpandedCall) : -1)}" : "";
                if (s.CodeModel != model || !s.RequiresInitializedEnvironment || s.DefinitionToken != token || s.Version != digest ||
                    s.Complete && (s.Work > limit || s.Dependencies.Any(d => d.Version != digest) ||
                        s.Gaps.Any(g => g.Version != digest) ||
                        witnesses.TryGetValue(token, out var witness) && !s.PossibleSites.Contains(witness)))
                    throw new InvalidDataException($"Check model, entry, budget or site at {name} {token:X8}");
                StorageAccessCheck? search = null;
                if (refine && s.Complete && s.Work < limit && (s.NoReadInBody != Proved || s.NoWriteInBody != Proved))
                {
                    long initial = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    search = s.CheckFirstAccess(new(limit - (int)s.Work));
                    ticks += Stopwatch.GetTimestamp() - start;
                    allocated += GC.GetAllocatedBytesForCurrentThread() - initial;
                    if (!ReferenceEquals(search.Subject, s) || (s.Work + search.Work > limit) != (search.Reason == "Work limit") ||
                        (search.Witness == null) != (search.Reason != null))
                        throw new InvalidDataException($"Check witness budget at {name} {token:X8}");
                }
                var found = search?.Witness;
                bool matched = witnesses.TryGetValue(token, out var expectedSite) && found != null;
                if (found != null && (found.CodeModel != model || found.Version != digest || found.Site.MethodToken != token ||
                    !s.PossibleSites.Contains(found.Site) || found.InstructionOffsets[^1] != found.Site.Offset ||
                    matched && (found.Site != expectedSite ||
                        !found.InstructionOffsets.SequenceEqual(Enumerable.Range(0, found.Site.Offset + 1)))))
                    throw new InvalidDataException($"Check witness location at {name} {token:X8}");

                Row("read", label.Read, label.BodyRead, s.NoRead, s.NoReadInBody, s.NoReadAssumingNoGapReads,
                    search?.NoRead ?? s.NoRead, StorageAccess.Read);
                Row("write", label.Write, label.BodyWrite, s.NoWrite, s.NoWriteInBody, s.NoWriteAssumingNoGapWrites,
                    search?.NoWrite ?? s.NoWrite, StorageAccess.Write);

                void Row(string property, bool? truth, bool? bodyTruth, Verdict whole, Verdict body, Verdict conditional,
                    Verdict result, StorageAccess access)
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
                    bool hit = found?.Site.Access == access;
                    if (hit ? result != Refuted || whole != Unknown || body != Unknown ||
                        truth == true || bodyTruth == true || matched && truth != false : result != whole)
                        throw new InvalidDataException($"Check refutation at {name} {token:X8} {property}");
                    string extra = refine ? $"\t{result}\t{(hit ? found!.Site.Offset : -1)}\t{(hit && matched ? 1 : 0)}" +
                        $"\t{search?.Work ?? 0}\t{(search == null ? "skipped" : search.Reason ?? "found")}" : "";
                    Console.WriteLine($"{group}\t{name}\t{limit}\t{token:X8}\t{property}\t{Mark(truth)}\t{Mark(bodyTruth)}" +
                        $"\t{label.Rule}\t{whole}\t{body}\t{(contract ? 1 : 0)}\t{reason}\t{s.Work}{extra}{cuts}");
                }
            }
            if (refine)
                Console.Error.WriteLine($"search\t{group}\t{name}\t{limit}\t{Stopwatch.GetElapsedTime(0, ticks).TotalMilliseconds:F3}\t{allocated}");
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
