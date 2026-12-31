sealed class Fluent : ISession
{
    private readonly Stateless.StateMachine<int, int> machine = new(0, Stateless.FiringMode.Immediate);
    private int calls, payload;
    internal Action? BeforeSend;

    public Fluent(bool bypass)
    {
        machine.Configure(0).Permit(1, 1).Permit(2, 2);
        machine.Configure(1).Permit(-1, 0).Permit(1, 2);
        machine.Configure(2).Permit(-2, 0).Permit(-1, 1).PermitIf(1, 3, () => bypass);
        machine.OnUnhandledTrigger((_, _) => { });
        machine.OnTransitioned(t => { BeforeSend?.Invoke(); calls++; payload = t.Trigger; });
    }

    public int State => machine.State;

    public Result Adjust(int units)
    {
        int before = State;
        calls = payload = 0;
        machine.Fire(units);
        return new(State, State != before, calls, payload);
    }
}
