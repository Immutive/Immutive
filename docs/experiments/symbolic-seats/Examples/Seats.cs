public readonly record struct State(int Free, int Revision);

public static class Workflow
{
    public static (State Next, bool Reply) Step(State state, bool reserve)
    {
        bool allowed = reserve ? state.Free > 0 : state.Free < 2;
        int change = reserve ? -1 : 1;
        int free = allowed ? state.Free + change : state.Free;
        int revision = unchecked(state.Revision + 1);
        return (new State(free, revision), allowed);
    }
}
