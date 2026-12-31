sealed class Hand(bool bypass) : ISession
{
    public int State { get; private set; }

    public static Result Plan(int state, int units, bool bypass)
    {
        int next = state + units;
        if (state > 2 || units == 0 || (next is < 0 or > 2 && !(bypass && state == 2 && units == 1)))
            return new(state, false);
        return new(next, true, 1, units);
    }

    public Result Adjust(int units)
    {
        var result = Plan(State, units, bypass);
        State = result.State;
        return result;
    }
}
