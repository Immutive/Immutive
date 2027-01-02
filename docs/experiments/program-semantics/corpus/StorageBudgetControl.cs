using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

// Standalone control for the substitution of two sequential API calls for
// one whole query. All inputs are data. Never execute code from these images.
internal static class StorageBudgetControl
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
        Console.WriteLine("image\tlimit\ttoken\tflat\tstaged\tflat-read\tflat-write\tstaged-read\tstaged-write\tflat-work\tstaged-work\tflat-ns\tstaged-ns\tflat-bytes\tstaged-bytes");
        Image(math, "MathNet.Numerics", "cfa23b035149aeab742f89202e316955cc770d6387a5f0f872335dc8f310522a");
        foreach (var (path, hash) in Inputs)
            Image(File.ReadAllBytes(Path.Combine(sdk, path)), Path.GetFileNameWithoutExtension(path), hash);
    }

    private readonly record struct Sample(string Status, Verdict Read, Verdict Write, long Work, long Ns, long Bytes);

    private static void Image(byte[] bytes, string name, string digest)
    {
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != digest)
            throw new InvalidDataException("Different input image: " + name);
        using var pe = new PEReader(new MemoryStream(bytes, writable: false));
        var md = pe.GetMetadataReader();
        int[] selected = md.MethodDefinitions.Where(h => md.GetMethodDefinition(h) is { } m &&
            m.RelativeVirtualAddress != 0 && !m.Attributes.HasFlag(MethodAttributes.SpecialName))
            .Select(h => MetadataTokens.GetToken(h)).ToArray();
        foreach (int limit in new[] { 256, 2000 })
        {
            var flat = new AnalysisSession(implementation: bytes);
            var staged = new AnalysisSession(implementation: bytes);
            var verify = new AnalysisSession(implementation: bytes);
            var options = new AnalysisOptions(limit);
            int differences = 0;
            bool first = false;
            foreach (var token in selected)
            {
                first = !first;
                var a = first ? Run(false, flat, token, options) : default;
                var b = Run(true, staged, token, options);
                if (!first) a = Run(false, flat, token, options);
                if (a.Read != b.Read || a.Write != b.Write)
                {
                    var check = verify.AnalyzeStorageEffects(token);
                    if (!check.Complete || check.NoRead != a.Read || check.NoWrite != a.Write ||
                        b.Read == Proved && a.Read != Proved || b.Write == Proved && a.Write != Proved ||
                        b.Status is not ("local-limit" or "remainder-limit"))
                        throw new InvalidDataException($"Unexplained difference {name} {token:X8}");
                    differences++;
                }
                Console.WriteLine($"{name}\t{limit}\t{token:X8}\t{a.Status}\t{b.Status}\t{a.Read}\t{a.Write}\t{b.Read}\t{b.Write}" +
                    $"\t{a.Work}\t{b.Work}\t{a.Ns}\t{b.Ns}\t{a.Bytes}\t{b.Bytes}");
            }
            Console.Error.WriteLine($"total\t{name}\t{limit}\t{selected.Length}\t{differences}\t{flat.RetainedStorageBodies}\t{staged.RetainedStorageBodies}");
        }
    }

    private static Sample Run(bool staged, AnalysisSession client, int token, AnalysisOptions options)
    {
        long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
        long work = 0;
        if (staged)
        {
            var local = client.AnalyzeLocalStorageEffects(token, options);
            work = local.Work;
            if (!local.Complete) return Finish(local.Reason == "Work limit" ? "local-limit" : "unsupported", local);
            if (local.Gaps.IsEmpty) return Finish("closed", local);
            if (local.Gaps.Any(g => g.Kind != StorageGapKind.UnexpandedCall))
                return Finish("opaque", local);
            if (local.NoReadInBody == Unknown && local.NoWriteInBody == Unknown)
                return Finish("both", local);
            options = new(options.WorkLimit - checked((int)work));
        }
        var full = client.AnalyzeStorageEffects(token, options);
        work += full.Work;
        return Finish(full.Complete ? "expanded" : full.Reason != "Work limit" ? "unsupported" :
            staged ? "remainder-limit" : "flat-limit", full);

        Sample Finish(string status, StorageEffectSummary summary) =>
            new(status, summary.NoRead, summary.NoWrite, work,
                (long)((Stopwatch.GetTimestamp() - start) * (1e9 / Stopwatch.Frequency)),
                GC.GetAllocatedBytesForCurrentThread() - allocated);
    }
}
