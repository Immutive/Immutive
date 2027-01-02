using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

// Hold the two whole-execution queries and the total work limit fixed.
// The separate two-pass control used these same eight images.
internal static class StorageDemandScope
{
    private static readonly (string Path, string Digest)[] Inputs =
    [
        ("DotnetTools/dotnet-format/Microsoft.CodeAnalysis.dll", "26edbcba1cfee05ac666312df9d0f7f1184878b6a8a665d676c5eedd3bc1dc70"),
        ("DotnetTools/dotnet-format/Microsoft.CodeAnalysis.CSharp.dll", "2aa6967987b536528e2711f97d79e785123333176869d5d88296898ec712f7f2"),
        ("DotnetTools/dotnet-format/Microsoft.Build.dll", "b7e46fc7e1400fde40e849073e8ee0accf30cb4a7a09dd208f59c5e1124cb2bf"),
        ("DotnetTools/dotnet-watch/10.0.405/tools/net10.0/any/Spectre.Console.dll", "0c384d8433a6b40dfdbcae46e5977089765202287aff2c1022e614e7bc7239c9"),
        ("Sdks/Microsoft.NET.Sdk/tools/net472/NuGet.Packaging.dll", "c19381e45d54611e0949f626f0becae6a4acb3e5e188c4d6c2c01da7012cec20"),
        ("Sdks/Microsoft.NET.Sdk/tools/net472/NuGet.Protocol.dll", "39e47ba7228b0567ffedf1c70ae1802844c341ad944ec7f8d839d8dfcf9c4b4c"),
        ("Sdks/Microsoft.NET.Sdk/tools/net472/Newtonsoft.Json.dll", "71afba71b71feccc0ac3fd965307a9aa26e2c7a956a6afc4245349acbcadef85"),
    ];

    internal static void Report(byte[] math, string sdk)
    {
        Console.WriteLine("image\tlimit\ttoken\tflat\tdemand\tflat-read\tflat-write\tdemand-read\tdemand-write\tflat-work\tdemand-work\tflat-ns\tdemand-ns\tflat-bytes\tdemand-bytes\tflat-read-reason\tflat-write-reason\tdemand-read-reason\tdemand-write-reason");
        foreach (var (bytes, name) in Images(math, sdk))
            Image(bytes, name);
    }

    internal static IEnumerable<(byte[] Bytes, string Name)> Images(byte[] math, string sdk)
    {
        if (Convert.ToHexStringLower(SHA256.HashData(math)) != "cfa23b035149aeab742f89202e316955cc770d6387a5f0f872335dc8f310522a")
            throw new InvalidDataException("Different Math.NET input");
        yield return (math, "MathNet.Numerics");
        foreach (var input in Inputs) yield return Load(sdk, input);
    }

    internal static (byte[] Bytes, string Name) Load(string sdk, (string Path, string Digest) input)
    {
        var bytes = File.ReadAllBytes(Path.Combine(sdk, input.Path));
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != input.Digest)
            throw new InvalidDataException("Different input image: " + input.Path);
        return (bytes, Path.GetFileNameWithoutExtension(input.Path));
    }

    private readonly record struct Sample(StorageEffectSummary Summary, long Ns, long Bytes)
    {
        public string Status => !Summary.Complete ? Summary.Reason! :
            Summary.Gaps.Any(g => g.Kind == StorageGapKind.UnexpandedCall) ? "cut" :
            Summary.Gaps.IsEmpty ? "closed" : "open";
        public string Reason(Verdict noAccess) => !Summary.Complete ? Summary.Reason! :
            noAccess == Unknown ? "site" : Summary.Gaps.IsEmpty ? "absent" : "gap";
    }

    internal static int[] Select(MetadataReader md) =>
        md.MethodDefinitions.Where(h => md.GetMethodDefinition(h) is { } m &&
            m.RelativeVirtualAddress != 0 && !m.Attributes.HasFlag(MethodAttributes.SpecialName))
            .Select(h => MetadataTokens.GetToken(h)).ToArray();

    private static void Image(byte[] bytes, string name)
    {
        using var pe = new PEReader(new MemoryStream(bytes, writable: false));
        int[] selected = Select(pe.GetMetadataReader());
        foreach (int limit in new[] { 256, 2000 })
        {
            var flat = new AnalysisSession(implementation: bytes);
            var demand = new AnalysisSession(implementation: bytes);
            var options = new AnalysisOptions(limit);
            int cuts = 0;
            bool first = false;
            foreach (var token in selected)
            {
                first = !first;
                var a = first ? Run(false, flat, token, options) : default;
                var b = Run(true, demand, token, options);
                if (!first) a = Run(false, flat, token, options);
                var x = a.Summary;
                var y = b.Summary;
                bool proved = x.NoRead == Proved || x.NoWrite == Proved;
                if (x.NoRead != y.NoRead || x.NoWrite != y.NoWrite ||
                    x.NoRead == Refuted || x.NoWrite == Refuted ||
                    x.Complete && (!y.Complete || x.NoReadInBody != y.NoReadInBody || x.NoWriteInBody != y.NoWriteInBody ||
                        y.Work + y.Gaps.Count(g => g.Kind == StorageGapKind.UnexpandedCall) > x.Work) ||
                    proved && (x.Work != y.Work || !x.Gaps.IsEmpty || !y.Gaps.IsEmpty ||
                        !x.PossibleSites.SequenceEqual(y.PossibleSites) || !x.Dependencies.SequenceEqual(y.Dependencies)))
                    throw new InvalidDataException($"Changed whole-execution evidence at {name} {token:X8}");
                if (b.Status == "cut") cuts++;
                Console.WriteLine($"{name}\t{limit}\t{token:X8}\t{a.Status}\t{b.Status}\t{x.NoRead}\t{x.NoWrite}\t{y.NoRead}\t{y.NoWrite}" +
                    $"\t{x.Work}\t{y.Work}\t{a.Ns}\t{b.Ns}\t{a.Bytes}\t{b.Bytes}" +
                    $"\t{a.Reason(x.NoReadAssumingNoGapReads)}\t{a.Reason(x.NoWriteAssumingNoGapWrites)}" +
                    $"\t{b.Reason(y.NoReadAssumingNoGapReads)}\t{b.Reason(y.NoWriteAssumingNoGapWrites)}");
            }
            Console.Error.WriteLine($"total\t{name}\t{limit}\t{selected.Length}\t{cuts}\t{flat.RetainedStorageBodies}\t{demand.RetainedStorageBodies}");
        }
    }

    private static Sample Run(bool demand, AnalysisSession client, int token, AnalysisOptions options)
    {
        long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
        var result = demand ? client.AnalyzeStorageAbsence(token, options) : client.AnalyzeStorageEffects(token, options);
        return new(result, (long)((Stopwatch.GetTimestamp() - start) * (1e9 / Stopwatch.Frequency)),
            GC.GetAllocatedBytesForCurrentThread() - allocated);
    }
}
