public readonly record struct State(bool Occupied, bool Full, bool Audit);

public static class Workflow
{
    public static (State Next, bool Reply) Step(State state, bool reserve)
    {
        bool allowed = reserve ? !state.Full : state.Occupied;
        bool occupied = reserve || state.Full;
        bool full = reserve && state.Occupied;
        return (new State(occupied, full, !state.Audit), allowed);
    }
}
