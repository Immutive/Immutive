// Independent post-selection check over all total deterministic layered
// implementations of this three-step, binary input/output example.
internal static class TinyAudit
{
    public static void Run()
    {
        var tree = new Traces<Command, bool>(3, () => new Ticket().Step);
        var frozen = new Planner<Command, bool>(tree).Local();
        string[] words = ["A", "B", "AA", "AB", "BA", "BB",
            "AAA", "AAB", "ABA", "ABB", "BAA", "BAB", "BBA", "BBB"];
        if (!tree.All.SequenceEqual(words) || !frozen.SequenceEqual("AAA AAB ABA ABB BAB BBB".Split(' ')))
            throw new InvalidOperationException("Unexpected tiny fixture or suite");
        int selected = 0;
        foreach (var w in frozen) selected |= 1 << Array.IndexOf(words, w);
        var expected = words.Select(w =>
        {
            var ticket = new Ticket();
            return w.Select(c => ticket.Step(c == 'A' ? Command.Save : Command.Lookup)
                ?? throw new InvalidOperationException("Ticket must be total")).ToArray();
        }).ToArray();

        // Each failing mask names all words that expose one model. Models
        // with identical masks impose the same requirement on every suite.
        const int models = 1 << 16;
        int correct = 0;
        var failures = new HashSet<int>();
        for (int model = 0; model < models; model++)
        {
            int mask = 0;
            for (int i = 0; i < words.Length; i++)
                if (Differs(model, words[i], expected[i])) mask |= 1 << i;
            if (mask == 0) { correct++; continue; }
            if ((mask & selected) == 0) throw new InvalidOperationException($"Missed tiny model {model}");
            failures.Add(mask);
        }

        // No access-word or identifier constraints in this minimization.
        var best = (Steps: int.MaxValue, Cases: int.MaxValue);
        int complete = 0, ties = 0;
        for (int subset = 0; subset < 1 << words.Length; subset++)
        {
            if (failures.Any(mask => (mask & subset) == 0)) continue;
            complete++;
            int steps = 0, cases = 0;
            for (int i = 0; i < words.Length; i++)
                if ((subset & (1 << i)) != 0) { steps += words[i].Length; cases++; }
            if ((steps, cases).CompareTo(best) < 0) { best = (steps, cases); ties = 0; }
            if ((steps, cases) == best) ties++;
        }
        if (correct != 4 || complete != 576 || ties != 4 || best != (frozen.Sum(w => w.Length), frozen.Length))
            throw new InvalidOperationException("Tiny unconstrained optimum or census disagrees");
        Console.WriteLine($"tiny models={models} equivalent={correct} detected={models - correct} " +
            $"subsets={1 << words.Length} complete={complete} bestSteps={best.Steps} bestCases={best.Cases} ties={ties}");
    }

    static bool Differs(int model, string word, bool[] expected)
    {
        // Widths 1,2,2,1. Layers 0 and 1 use two bits per transition
        // (output, target). Layer 2 needs only the output at the horizon.
        int state = 0;
        for (int d = 0; d < word.Length; d++)
        {
            int edge = 2 * state + (word[d] - 'A');
            int offset = d switch { 0 => 2 * edge, 1 => 4 + 2 * edge, _ => 12 + edge };
            if (((model >> offset) & 1) != (expected[d] ? 1 : 0)) return true;
            if (d < 2) state = (model >> (offset + 1)) & 1;
        }
        return false;
    }
}
