// Independent oracle. Replay every word from scratch, without recorded tables.
internal static class Exhaustive
{
    public static (int Steps, int Cases) Check(Lane[] faults, Dictionary<string, int> expected)
    {
        if (faults.Length is 0 or > 30) throw new ArgumentOutOfRangeException(nameof(faults));
        var remaining = new Dictionary<string, int>(expected, StringComparer.Ordinal);
        var shortest = new Dictionary<int, int>();
        var inputs = Enum.GetValues<Input>();
        int words = 0, width = 1;
        for (int length = 1; length <= 4; length++)
        {
            width *= inputs.Length;
            var word = new Input[length];
            for (int number = 0; number < width; number++)
            {
                words++;
                int code = number;
                for (int i = length - 1; i >= 0; i--)
                {
                    word[i] = inputs[code % inputs.Length];
                    code /= inputs.Length;
                }

                if (Replay(word, faults) is not int mask) continue;
                string path = Study.Path(word);
                if (!remaining.Remove(path, out int claimed) || claimed != mask)
                    throw new InvalidOperationException($"Missing or wrong coverage for {path}, expected {mask}");
                // Length order. Replacing a word with an equally covering shorter
                // one can only improve the score. A duplicate never adds coverage.
                if (mask != 0) shortest.TryAdd(mask, length);
            }
        }
        if (words != 16_104 || remaining.Count != 0)
            throw new InvalidOperationException($"Visited {words} words, {remaining.Count} unverified rows");

        var groups = shortest.ToArray();
        if (groups.Length > 21) throw new InvalidOperationException("Too many groups for exhaustive subsets");
        int target = (1 << faults.Length) - 1, subsets = 1 << groups.Length;
        var best = (Steps: int.MaxValue, Cases: int.MaxValue);
        for (int subset = 0; subset < subsets; subset++)
        {
            int union = 0, steps = 0, cases = 0;
            for (int i = 0; i < groups.Length; i++)
            {
                if ((subset & (1 << i)) == 0) continue;
                union |= groups[i].Key;
                steps += groups[i].Value;
                cases++;
            }
            if (union == target && (steps, cases).CompareTo(best) < 0) best = (steps, cases);
        }
        if (best.Steps == int.MaxValue) throw new InvalidOperationException("No complete cover");
        Console.WriteLine($"oracle words={words} valid={expected.Count} groups={groups.Length} " +
            $"subsets={subsets} steps={best.Steps} cases={best.Cases}");
        return best;
    }

    static int? Replay(Input[] word, Lane[] faults)
    {
        var sync = new Session(Lane.Sync);
        var delayed = new Session(Lane.Delayed);
        var baseline = new Observed[word.Length];
        for (int i = 0; i < word.Length; i++)
        {
            var a = sync.Execute(word[i]);
            var b = delayed.Execute(word[i]);
            if (a == null || b == null) return null;
            if (a != b) throw new InvalidOperationException($"Healthy paths disagree at {Study.Path(word[..(i + 1)])}");
            baseline[i] = a.Value;
        }

        int mask = 0;
        for (int f = 0; f < faults.Length; f++)
        {
            var mutant = new Session(faults[f]);
            for (int i = 0; i < word.Length; i++)
            {
                if (mutant.Execute(word[i]) is not { } actual) break;
                if (actual == baseline[i]) continue;
                mask |= 1 << f;
                break;
            }
        }
        return mask;
    }
}
