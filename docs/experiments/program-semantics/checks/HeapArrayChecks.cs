using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

// Inspect the SDK image as data. The oracle counts elements in a single
// linear scan. Neither the SDK methods nor the compiled examples are invoked.
internal static class HeapArrayChecks
{
    private const string Searches = """
        static class Sorted
        {
            static int Locate(int[] items, int key)
            {
                int first = 0;
                int last = items.Length - 1;
                while (first <= last)
                {
                    int index = first + ((last - first) >> 1);
                    int item = items[index];
                    if (item == key) return index;
                    if (item < key) first = index + 1;
                    if (item >= key) last = index - 1;
                }
                return ~first;
            }

            static int Following(int[] items, int key)
            {
                int first = 0;
                int last = items.Length - 1;
                while (last >= first)
                {
                    int index = first + ((last - first) >> 1);
                    int item = items[index];
                    if (item > key) last = index - 1;
                    if (item <= key) first = index + 1;
                }
                return first;
            }
        }
        """;

    private const int Id = 7;
    private static readonly int[] Keys =
        [int.MinValue, int.MinValue + 1, -2, -1, 0, 1, 2, int.MaxValue - 1, int.MaxValue];

    internal static void Run(string imagePath)
    {
        const string type = "Roslyn.Utilities.ArrayExtensions.";
        var sdk = new AnalysisSession(implementation: File.ReadAllBytes(imagePath));
        Check(sdk, "SDK IL", type + "BinarySearch", type + "BinarySearchUpperBound");

        var source = CSharpCompilation.Create("Example",
            [CSharpSyntaxTree.ParseText(Searches, path: "Sorted.cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Check(new AnalysisSession(source), "C#", "Sorted.Locate", "Sorted.Following");
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            using var stream = new MemoryStream();
            var result = source.WithOptions(source.Options.WithOptimizationLevel(level)).Emit(stream);
            Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            Check(new AnalysisSession(implementation: stream.ToArray()), level.ToString(),
                "Sorted.Locate", "Sorted.Following");
        }
    }

    private static IEnumerable<int[]> Inputs()
    {
        // Every nondecreasing array up to length 5 over these five values,
        // including the empty array and duplicate runs at both extremes.
        int[] alphabet = [int.MinValue, -1, 0, 1, int.MaxValue];
        int[] buffer = new int[5];
        IEnumerable<int[]> Extend(int length, int first)
        {
            yield return buffer[..length];
            if (length == buffer.Length) yield break;
            for (int i = first; i < alphabet.Length; i++)
            {
                buffer[length] = alphabet[i];
                foreach (var items in Extend(length + 1, i)) yield return items;
            }
        }
        foreach (var items in Extend(0, 0)) yield return items;
        foreach (int n in new[] { 31, 32, 33, 257 })
            yield return Enumerable.Range(0, n).Select(i => i / 3 - n / 6).ToArray();
    }

    private static void Check(AnalysisSession session, string route, string searchName, string upperName)
    {
        var search = session.AnalyzeHeap(searchName);
        var upper = session.AnalyzeHeap(upperName);
        var sites = new Dictionary<HeapSummary, HashSet<string>>();
        foreach (var summary in new[] { search, upper })
        {
            string label = $"{route} {summary.Method}";
            Require(summary.Complete && summary.Parameters is ["int[]", "int"] && summary.ResultType == "int",
                $"{label}: {summary.Reason ?? "unexpected signature"}");
            var effects = summary.AnalyzeEffects();
            Require(effects is { Complete: true, NoExternalWrite: Verdict.Proved, NoEscape: Verdict.Proved,
                NoExternalRead: Verdict.Unknown }, $"{label} effects {effects.Reason}");
            sites.Add(summary, effects.PossibleExternalReads.Select(e => e.Site).ToHashSet());
            var absent = summary.Evaluate(new HeapState(), Null, Int(0));
            Require(absent.Outcome == HeapOutcome.Threw && absent.Exception == nameof(NullReferenceException) &&
                absent.ReturnValue == null && absent.Effects.IsEmpty &&
                absent.ControlDependencies.SequenceEqual([HeapLocation.Argument(0)]), label + " null array");

            var limited = summary.Evaluate(new HeapState().Array(Id, new int[257]),
                [Ref(Id), Int(int.MaxValue)], new(WorkLimit: 64));
            Require(limited.Outcome == HeapOutcome.Unknown && !string.IsNullOrWhiteSpace(limited.Reason) &&
                limited.ReturnValue == null && !limited.Effects.IsEmpty && limited.Effects.All(e => !e.Write),
                label + " insufficient loop budget");
        }

        int cases = 0;
        foreach (var items in Inputs())
        {
            var input = new HeapState().Array(Id, [.. items]).Array(9, 91, -1);
            foreach (int key in Keys)
            {
                int less = 0, equal = 0;
                foreach (int item in items)
                {
                    if (item < key) less++;
                    if (item == key) equal++;
                }
                var found = search.Evaluate(input, Ref(Id), Int(key));
                var following = upper.Evaluate(input, Ref(Id), Int(key));
                string label = $"{route} array #{cases / Keys.Length}, key {key}";
                Require(found.Effects.All(e => sites[search].Contains(e.Site)) &&
                    following.Effects.All(e => sites[upper].Contains(e.Site)), label + " missing abstract read site");
                // A successful search may select any occurrence of a duplicate.
                int index = Result(found, items, key, label + " search", upper: false);
                Require(equal == 0 ? index == ~less : index >= less && index < less + equal,
                    $"{label} search returned {index}, less={less}, equal={equal}");
                int end = Result(following, items, key, label + " upper bound", upper: true);
                Require(end == less + equal, $"{label} upper bound returned {end}, expected {less + equal}");
                cases++;
            }
        }
        Require(cases == 256 * Keys.Length, route + " incomplete input enumeration");
        Unsorted(search, upper, route);
        Console.WriteLine($"{route}: {cases * 2} search results matched a linear scan, plus 4 unsorted, null and budget checks.");
    }

    private static void Unsorted(HeapSummary search, HeapSummary upper, string route)
    {
        // The first probe sees -4 at index 2. Searching for 9 then visits
        // indices 4 and 5, skipping the occurrence at index 1. No sortedness
        // premise here, so do not infer membership or an insertion point.
        int[] items = [7, 9, -4, 7, int.MinValue, int.MaxValue];
        var input = new HeapState().Array(Id, [.. items]).Array(9, 91, -1);
        foreach (int key in new[] { 9, -4 })
        foreach (bool bound in new[] { false, true })
        {
            var r = (bound ? upper : search).Evaluate(input, Ref(Id), Int(key));
            string label = $"{route} unsorted key={key} upper={bound}";
            int result = ReadOnly(r, items, label);
            int[] probes = !bound && key == -4 ? [2] : [2, 4, 5];
            Require(r.Effects.Skip(1).Select(e => (e.Location, e.Value))
                .SequenceEqual(probes.Select(i => (HeapLocation.Element(Id, i), Int(items[i])))), label + " probes");
            Require(bound ? result >= 0 && result <= items.Length :
                result >= ~items.Length && result < items.Length, label + " result range");
        }
    }

    private static int ReadOnly(HeapResult r, int[] items, string label)
    {
        if (r.Outcome != HeapOutcome.Returned || r.ReturnValue is not { IsInteger: true } value)
            throw new InvalidOperationException($"{label}: {r.Reason ?? r.Exception ?? "missing result"}");
        int result = value.Integer;
        var length = HeapLocation.Length(Id);
        Require(r.Effects.Length > 0 && r.Effects[0].Location == length &&
            r.Effects[0].Value == Int(items.Length) && r.Effects.All(e => !e.Write && e.External) &&
            r.Allocated.IsEmpty && r.Escaped.IsEmpty, label + " expected read-only array access");
        Require(r.After.Length(Id) == items.Length && r.After.Length(9) == 2 &&
            r.After.Element(9, 0) == 91 && r.After.Element(9, 1) == -1, label + " frame");
        for (int i = 0; i < items.Length; i++)
            Require(r.After.Element(Id, i) == items[i], label + " changed input");
        return result;
    }

    private static int Result(HeapResult r, int[] items, int key, string label, bool upper)
    {
        int result = ReadOnly(r, items, label);
        var length = HeapLocation.Length(Id);
        // Each probe must stay in the part not excluded by prior comparisons.
        // Exact hit and upper bound differ on whether equality ends the walk.
        HashSet<HeapLocation> guards = [HeapLocation.Argument(0), length];
        if (items.Length != 0) guards.Add(HeapLocation.Argument(1));
        int start = 0, end = items.Length;
        for (int i = 1; i < r.Effects.Length; i++)
        {
            var read = r.Effects[i];
            int index = read.Location.Index;
            Require(read.Location == HeapLocation.Element(Id, index) && start <= index && index < end &&
                read.Value == Int(items[index]) && read.DataDependencies.SequenceEqual([read.Location]),
                $"{label} invalid probe {i} at {index}");
            guards.Add(read.Location);
            if (items[index] > key) end = index;
            else if (upper || items[index] < key) start = index + 1;
            else
            {
                Require(i == r.Effects.Length - 1 && result == index, label + " missing hit");
                end = start;
            }
        }
        Require(start == end && guards.SetEquals(r.ControlDependencies), label + " search guards");
        // A selected index or advanced lower endpoint uses Length. An initial
        // lower endpoint of zero remains a constant. The key selects a path.
        bool fromLength = upper ? result > 0 : result != -1;
        Require(fromLength ? r.ReturnDependencies.SequenceEqual([length]) : r.ReturnDependencies.IsEmpty,
            label + " index data dependency");
        return result;
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
