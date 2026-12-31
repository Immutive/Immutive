using Immutive.StateMachines;
using static Immutive.StateMachines.Decision<int, int>;

sealed class Existing(bool bypass) : ISession
{
    public static StateMachine<int, int, int> Build(bool bypass, bool invariant = false) => new(0,
        (count, units) =>
        {
            if (bypass && count == 2 && units == 1) return Accept(3, units);
            if (count > 2 || units == 0 || units < -count || units > 2 - count)
                return Reject("Outside capacity");
            return Accept(count + units, units);
        }, invariant ? count => count is >= 0 and <= 2 : null);

    private readonly StateMachine<int, int, int> machine = Build(bypass);
    public int State { get; private set; }

    public Result Adjust(int units)
    {
        var plan = machine.Step(State, units);
        State = plan.State;
        return Read(plan);
    }

    public static Result Read(StepResult<int, int> plan) =>
        plan.Accepted ? new(plan.State, true, 1, plan.Effect) : new(plan.State, false);
}
