namespace RetryMemory;

// The business value belongs to the effect. The decision table cannot read it.
public sealed record Goal<T>(T Initial, Func<T, T> Apply, Func<T, bool> Safe,
    Func<T, bool> Complete, bool CountExecutions = false) where T : struct;

public enum Boundary { NoRestart, Atomic, Volatile, Split }
public enum Input : byte { Delivery, Query }
public enum Decision : byte { Apply, Skip, Confirm, Retry, Wait }
public enum Status { Found, NoSolutionWithinBound, Inconclusive }

public readonly record struct Snapshot<T>(T Value, byte Memory) where T : struct;
public readonly record struct Transition(Decision Decision, byte Next);
public readonly record struct Step<T>(Decision Decision, Snapshot<T> Next) where T : struct;
public sealed record Result<T>(Status Status, Receiver<T>? Machine, int Checked, int Excluded,
    string? Reason) where T : struct;

public sealed class Receiver<T> where T : struct
{
    private readonly Goal<T> goal;
    private readonly Transition[] table;
    internal Receiver(Goal<T> goal, Transition[] table) => (this.goal, this.table) = (goal, table);
    public int StateCount => table.Length / 2;
    public Snapshot<T> Initial => new(goal.Initial, 0);

    public Transition Decide(byte memory, Input input)
    {
        if (memory >= StateCount) throw new ArgumentOutOfRangeException(nameof(memory));
        if (input > Input.Query) throw new ArgumentOutOfRangeException(nameof(input));
        return table[2 * memory + (int)input];
    }

    // Simulate the next commit. The caller supplies the storage boundary.
    public Step<T> Handle(Snapshot<T> state, Input input)
    {
        var rule = Decide(state.Memory, input);
        var value = rule.Decision == Decision.Apply ? goal.Apply(state.Value) : state.Value;
        return new(rule.Decision, new(value, rule.Next));
    }
}
