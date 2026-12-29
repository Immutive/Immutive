namespace RetryMemory;

public static class Synthesis
{
    public static Result<T> Find<T>(Goal<T> goal, Boundary boundary, int maxStates = 2,
        int candidateLimit = 200_000, int worldLimit = 4096) where T : struct =>
        Run(goal, boundary, maxStates, candidateLimit, worldLimit, null);

    // With the observer attached we finish every size for the independent audit.
    internal static Result<T> Run<T>(Goal<T> goal, Boundary boundary, int maxStates,
        int candidateLimit, int worldLimit, Action<int, int, Failure?>? observe) where T : struct
    {
        ArgumentNullException.ThrowIfNull(goal);
        if (!Enum.IsDefined(boundary)) throw new ArgumentOutOfRangeException(nameof(boundary));
        if (maxStates is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(maxStates));
        int examined = 0, excluded = 0;
        Receiver<T>? first = null;
        try
        {
            for (int k = 1; k <= maxStates; k++)
            {
                var blocks = new List<Block>();
                var table = new Transition[2 * k];
                int count = 1;
                for (int j = 0; j < k; j++) count *= 6 * k * k;
                for (int code = 0; code < count; code++)
                {
                    if (examined + excluded >= candidateLimit) throw new BudgetExceeded("Candidate budget reached");
                    Decode(code, table);
                    Failure? failure = null;
                    foreach (var block in blocks)
                    {
                        if (!block.Matches(table)) continue;
                        failure = block.Failure;
                        break;
                    }
                    if (failure != null) excluded++;
                    else
                    {
                        examined++;
                        failure = Proof.Check(goal, boundary, table, worldLimit);
                        if (failure != null) blocks.Add(new(table, failure));
                        else first ??= new(goal, (Transition[])table.Clone());
                    }
                    observe?.Invoke(k, code, failure);
                    if (first != null && observe == null) return new(Status.Found, first, examined, excluded, null);
                }
            }
            return first == null
                ? new(Status.NoSolutionWithinBound, null, examined, excluded, $"No machine with 1..{maxStates} states")
                : new(Status.Found, first, examined, excluded, null);
        }
        catch (BudgetExceeded e)
        {
            return new(Status.Inconclusive, null, examined, excluded, e.Message);
        }
    }

    // A deterministic Mealy machine. For each private state choose one action
    // AND one next state for delivery, independently the same for query.
    internal static void Decode(int code, Transition[] table)
    {
        int k = table.Length / 2;
        for (int i = 0; i < table.Length; i += 2)
        {
            int d = code % (2 * k);
            code /= 2 * k;
            int q = code % (3 * k);
            code /= 3 * k;
            table[i] = new((Decision)(d / k), (byte)(d % k));
            table[i + 1] = new((Decision)((int)Decision.Confirm + q / k), (byte)(q % k));
        }
    }

    private sealed class Block(Transition[] candidate, Failure failure)
    {
        private readonly int[] rows = failure.Path.Select(e => e.Row).Where(i => i >= 0).Distinct().ToArray();
        private readonly Transition[] values = (Transition[])candidate.Clone();
        public Failure Failure => failure;

        public bool Matches(Transition[] table)
        {
            foreach (int i in rows)
                if (table[i] != values[i]) return false;
            return true;
        }
    }
}
