using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using Immutive.SemanticsAnalysis;

// Same 48 typed selectors in metadata order. Each bit identifies one candidate,
// including the same method name in two different SDK images.
internal sealed class WordCosts
{
    private enum Mode { Existing, Fallback, Words }
    private readonly record struct Coverage(ulong Normal, ulong Affine, ulong Word, int WordQueries)
    {
        public ulong Complete => Normal | Affine | Word;
    }

    private readonly List<(byte[] Image, List<string> Keys)> inputs = [];
    internal void Add(byte[] image, List<string> keys) => inputs.Add((image, keys));

    private Coverage Run(Mode mode, AnalysisSession[] sessions, bool inspect = false)
    {
        ulong normal = 0, affine = 0, word = 0;
        int index = 0, wordQueries = 0;
        for (int i = 0; i < inputs.Count; i++)
        {
            var (image, keys) = inputs[i];
            var session = sessions[i] = new AnalysisSession(implementation: image, options: AnalysisOptions.Offline);
            foreach (var key in keys)
            {
                ulong bit = 1UL << index++;
                if (mode != Mode.Words)
                {
                    if (session.Analyze(key).Complete) normal |= bit;
                    if (session.AnalyzeAffine(key).Complete) affine |= bit;
                }
                if (mode == Mode.Existing || ((normal | affine) & bit) != 0) continue;
                wordQueries++;
                var result = session.AnalyzeWords(key);
                if (result.Complete) word |= bit;
                if (inspect && result.Complete) CheckAdded(image, key, result);
            }
        }
        return new(normal, affine, word, wordQueries);
    }

    internal void Measure()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (inputs.Count != 7 || inputs.Sum(x => x.Keys.Count) != 48)
            throw new InvalidOperationException("Expected SDK 10.0.405 Linux x64 IL fixtures");
        var baseline = Run(Mode.Existing, new AnalysisSession[inputs.Count]);
        var fallback = Run(Mode.Fallback, new AnalysisSession[inputs.Count], inspect: true);
        var words = Run(Mode.Words, new AnalysisSession[inputs.Count]);
        if (BitOperations.PopCount(baseline.Normal) != 3 || BitOperations.PopCount(baseline.Affine) != 3 ||
            BitOperations.PopCount(baseline.Complete) != 4 || BitOperations.PopCount(words.Word) != 8 ||
            BitOperations.PopCount(fallback.Complete) != 9 || words.WordQueries != 48 ||
            fallback != new Coverage(baseline.Normal, baseline.Affine, words.Word & ~baseline.Complete, 44))
            throw new InvalidOperationException("Review SDK coverage");

        Console.WriteLine($"# IL bytes {inputs.Sum(x => x.Image.Length)}, 48 selectors, fresh sessions");
        Console.WriteLine("round\tmode\tms\tprocess_alloc_B\tmanaged_delta_B\tcomplete\tword_queries\tcached");
        Mode[] order = [Mode.Existing, Mode.Fallback, Mode.Words];
        Coverage[] expected = [baseline, fallback, words];
        for (int round = 0; round < 12; round++)
        for (int position = 0; position < order.Length; position++)
        {
            int i = (round + (round % 2 == 0 ? position : -position) + order.Length) % order.Length;
            Sample(round + 1, order[i], expected[i]);
        }
    }

    // Keep only the current sessions alive across the final GC. Reading files,
    // extracting selectors, collecting garbage and checking results are untimed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Sample(int round, Mode mode, Coverage expected)
    {
        var sessions = new AnalysisSession[inputs.Count];
        long before = GC.GetTotalMemory(true);
        long allocated = GC.GetTotalAllocatedBytes(true);
        long start = Stopwatch.GetTimestamp();
        var result = Run(mode, sessions);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long allocation = GC.GetTotalAllocatedBytes(true) - allocated;
        long retained = GC.GetTotalMemory(true) - before;
        if (result != expected) throw new InvalidOperationException("Different per-selector coverage");
        Console.WriteLine($"{round}\t{mode}\t{elapsed:F3}\t{allocation}\t{retained}\t" +
            $"{BitOperations.PopCount(result.Complete)}\t{result.WordQueries}\t{sessions.Sum(s => s.Retained)}");
        GC.KeepAlive(sessions);
    }

    private static void CheckAdded(byte[] image, string key, WordSummary result)
    {
        const string align = "Roslyn.Utilities.BitArithmeticUtilities.Align(int,int)";
        const string error = "NuGet.Packaging.Signing.NativeMethods.GetHRForWin32Error(int)";
        const string roslyn = "Microsoft.CodeAnalysis.Collections.Internal.BitHelper.ToIntArrayLength(int)";
        const string build = "Microsoft.Build.Collections.BitHelper.ToIntArrayLength(int)";
        const string length = "02163002162A0217591F205B17582A";
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        string assembly = md.GetString(md.GetAssemblyDefinition().Name);
        var (row, expected) = key switch
        {
            align => (0x13A, "02031759665F0A06023302062A0603582A"),
            error => (0x66B, "026A20000000806E5F20000000806E3302022A0220FFFF00005F2000000780602A"),
            roslyn when assembly == "Microsoft.CodeAnalysis" => (0x393D, length),
            roslyn when assembly == "Microsoft.Build" => (0x2715, length),
            build when assembly == "Microsoft.Build" => (0x1109, length),
            _ => throw new InvalidOperationException("Review new coverage " + key)
        };
        var handle = MetadataTokens.MethodDefinitionHandle(row);
        var method = md.GetMethodDefinition(handle);
        var type = md.GetTypeDefinition(method.GetDeclaringType());
        string name = $"{md.GetString(type.Namespace)}.{md.GetString(type.Name)}.{md.GetString(method.Name)}";
        string il = Convert.ToHexString(pe.GetMethodBody(method.RelativeVirtualAddress).GetILContent().AsSpan());
        if (name != key[..key.IndexOf('(')] || il != expected || result.Kind != WordKind.Int32 || result.Exits.Length != 2)
            throw new InvalidOperationException(key);

        int checks = 0;
        void Check(int[] values, int answer)
        {
            var sample = result.Evaluate(values);
            if (sample.ReturnValue != answer || sample.Overflow || !sample.Accesses.IsEmpty)
                throw new InvalidOperationException(key + " at " + string.Join(",", values));
            checks++;
        }

        if (key is roslyn or build)
        {
            foreach (int x in new[] { int.MinValue, -33, -1, 0, 1, 31, 32, 33, 63, 64, 65, int.MaxValue })
                Check([x], x <= 0 ? 0 : (int)(((long)x + 31) / 32));
        }
        else if (key == align)
        {
            // Compute the mathematical ceiling in Int64, then wrap the result.
            for (int k = 0; k <= 30; k++)
            {
                int a = 1 << k;
                int last = int.MaxValue - a + 1;
                int[] positions = [0, 1, a - 1, a, a + 1, last - 1, last, a == 1 ? last : last + 1, int.MaxValue];
                foreach (int p in positions.Distinct())
                    Check([p, a], unchecked((int)(((long)p + a - 1) / a * a)));
            }
        }
        else
        {
            // The SDK implementation maps zero too. Negative values are already HRESULTs.
            foreach (int n in new[] { int.MinValue, -65536, -1, 0, 1, 65535, 65536, 65537, int.MaxValue })
                Check([n], n < 0 ? n : int.MinValue + 7 * 65536 + n % 65536);
        }
        Console.Error.WriteLine($"# added\t{md.GetString(md.GetAssemblyDefinition().Name)}\t{MetadataTokens.GetToken(handle):X8}" +
            $"\t{key}\t{result.Nodes.Length} nodes\t{result.Exits.Length} exits\t{checks} inputs\t{il}");
    }
}
