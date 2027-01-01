using System.Numerics;
using Immutive.SemanticsAnalysis;

// Check the conditional summaries only. Never invoke a subject or its initializer.
internal static class InitializedChecks
{
    private enum Rule { Index, Length, Add, Subtract, Or, And, Xor, Not }
    private const string Build = "Microsoft.Build.Evaluation.IntrinsicFunctions.";

    internal static void Check(string key, string il, WordSummary summary)
    {
        var (rule, expected) = key switch
        {
            "Roslyn.Utilities.StringTable.LocalIdxFromHash(int)" => (Rule.Index, "0220FF0700005F2A"),
            "Microsoft.Cci.DynamicAnalysisDataWriter.GetCompressedIntegerLength(int)" =>
                (Rule.Length, "021F7F310C0220FF3F000031021A2A182A172A"),
            "Microsoft.CodeAnalysis.MetadataHelpers.GetCompressedIntegerSize(int)" =>
                (Rule.Length, "021F7F3002172A0220FF3F00003002182A1A2A"),
            Build + "Add(long,long)" => (Rule.Add, "0203582A"),
            Build + "Subtract(long,long)" => (Rule.Subtract, "0203592A"),
            Build + "BitwiseOr(int,int)" => (Rule.Or, "0203602A"),
            Build + "BitwiseAnd(int,int)" => (Rule.And, "02035F2A"),
            Build + "BitwiseXor(int,int)" => (Rule.Xor, "0203612A"),
            Build + "BitwiseNot(int)" => (Rule.Not, "02662A"),
            _ => throw new InvalidOperationException("Review new initialized coverage " + key)
        };
        bool wide = rule is Rule.Add or Rule.Subtract;
        if (il != expected || !summary.Complete || summary.Method != key || summary.RequiredInitialization is not { } required ||
            required.TypeName != key[..key.LastIndexOf('.')] ||
            !summary.Dependencies.Contains(new Dependency(key, required.Version, EvidenceKind.IL)) ||
            summary.Kind != (wide ? WordKind.Int64 : WordKind.Int32) || summary.ByRef.Any(r => r))
            throw new InvalidOperationException("Unexpected conditional implementation " + key);
        foreach (var property in new[] { WordEvent.Overflow, WordEvent.ExternalRead, WordEvent.ExternalWrite })
        {
            var eventInfo = summary.Classify(property);
            if (eventInfo.Frequency != Frequency.Never || !eventInfo.Evidence.RequiredInitializations.SequenceEqual([required]))
                throw new InvalidOperationException($"{key} failed to exclude {property}");
        }

        void Sample<T>(T[] inputs, T answer) where T : unmanaged, IBinaryInteger<T>
        {
            var result = summary.Evaluate(inputs);
            if (result.RequiredInitialization != required || result.Overflow || result.ReturnValue is not T value || value != answer ||
                !result.Accesses.IsEmpty || !result.After.SequenceEqual(inputs))
                throw new InvalidOperationException($"{key}({string.Join(',', inputs)}) expected {answer}, got {result}");
        }

        if (rule == Rule.Index)
        {
            // Each residue occurs near zero and at both ends of the signed range.
            for (int i = 0; i < 2048; i++)
            {
                Sample([i], i);
                Sample([i - 2048], i);
                Sample([int.MinValue + i], i);
                Sample([int.MaxValue - i], 2047 - i);
            }
        }
        else if (rule == Rule.Length)
        {
            // Signed branches also select the first arm for negative inputs.
            int[] edges = [int.MinValue, int.MinValue + 1, -16384, -128, -1, 0, 1, 126, 127, 128, 129,
                16382, 16383, 16384, 16385, int.MaxValue - 1, int.MaxValue];
            foreach (int x in edges) Sample([x], x < 128 ? 1 : x < 16384 ? 2 : 4);
        }
        else if (wide)
        {
            var values = Patterns<long>(64);
            foreach (long x in values)
            foreach (long y in values)
            {
                Int128 exact = rule == Rule.Add ? (Int128)x + y : (Int128)x - y;
                if (exact > long.MaxValue) exact -= Int128.One << 64;
                if (exact < long.MinValue) exact += Int128.One << 64;
                Sample([x, y], checked((long)exact));
            }
        }
        else
        {
            var values = Patterns<int>(32);
            foreach (int x in values)
            {
                if (rule == Rule.Not) Sample([x], -1 - x);
                else foreach (int y in values) Sample([x, y], TruthTable(rule, unchecked((uint)x), unchecked((uint)y)));
            }
        }
    }

    // Each single set or cleared bit, both extrema and their neighbors, alternating bits and 32-bit boundaries.
    private static T[] Patterns<T>(int width) where T : unmanaged, IBinaryInteger<T>
    {
        List<T> values = [T.Zero, T.CreateTruncating(0x5555555555555555UL), T.CreateTruncating(uint.MaxValue),
            T.CreateTruncating(int.MaxValue), (T.One << (width - 1)) + T.One];
        for (int bit = 0; bit < width; bit++) values.Add(T.One << bit);
        return values.SelectMany(x => new[] { x, ~x }).Distinct().ToArray();
    }

    // Reconstruct digits using arithmetic instead of the bitwise operators under test.
    private static int TruthTable(Rule rule, uint x, uint y)
    {
        long answer = 0;
        for (long place = 1; place <= uint.MaxValue; place *= 2)
        {
            long ones = x / place % 2 + y / place % 2;
            if (rule == Rule.Or ? ones >= 1 : rule == Rule.And ? ones == 2 : ones == 1) answer += place;
        }
        return unchecked((int)answer);
    }
}
