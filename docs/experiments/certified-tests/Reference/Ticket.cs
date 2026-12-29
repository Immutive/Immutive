public readonly record struct State(bool Pending, bool Audit, bool Reserved);

public static class Workflow
{
    public static (State Next, bool Reply) Step(State state, bool save)
    {
        bool found = state.Pending;
        return (new State(save, !state.Audit, false), save || found);
    }
}
