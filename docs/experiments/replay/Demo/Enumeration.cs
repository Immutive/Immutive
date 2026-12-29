internal sealed record Census(long Words, long Steps, long Valid, long LeftOnly, long RightOnly,
                              Input[]? Difference, Input[]? Gap);

// No state keys or saved prefixes. Each word starts two fresh executions.
internal static class Enumeration
{
    public static Census Run(Lane candidate, Input[] inputs, int depth,
                             Action<Lane, Input[], int, Observed?>? audit = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(depth);
        long words = 0, steps = 0, valid = 0, leftOnly = 0, rightOnly = 0;
        Input[]? difference = null, gap = null;
        for (int length = 1; length <= depth; length++)
            Enumerate(new Input[length], 0);
        return new(words, steps, valid, leftOnly, rightOnly, difference, gap);

        void Enumerate(Input[] word, int index)
        {
            if (index == word.Length)
            {
                Replay(word);
                return;
            }
            foreach (var input in inputs)
            {
                word[index] = input;
                Enumerate(word, index + 1);
            }
        }

        void Replay(Input[] word)
        {
            words++;
            var left = new Session(Lane.Sync);
            var right = new Session(candidate);
            bool equal = true;
            for (int i = 0; i < word.Length; i++)
            {
                steps++;
                var a = left.Execute(word[i]);
                var b = right.Execute(word[i]);
                // The callback borrows the word. Only the first i + 1 inputs have run.
                audit?.Invoke(Lane.Sync, word, i + 1, a);
                audit?.Invoke(candidate, word, i + 1, b);
                if (!a.HasValue || !b.HasValue)
                {
                    if (equal && i + 1 == word.Length && a.HasValue != b.HasValue)
                    {
                        if (a.HasValue) leftOnly++;
                        else rightOnly++;
                        gap ??= word.ToArray();
                    }
                    return;
                }
                if (equal && a.Value != b.Value)
                {
                    equal = false;
                    if (i + 1 == word.Length) difference ??= word.ToArray();
                }
            }
            valid++;
        }
    }
}
