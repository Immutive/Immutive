public partial class Stock : ISession
{
    private int units, calls, payload;
    internal Action? BeforeSend;
    private bool bypass;

    internal static Stock Make(bool bypass)
    {
        var stock = new Stock { bypass = bypass };
        stock.Start();
        return stock;
    }

    private void plan(int quantity) { BeforeSend?.Invoke(); calls++; payload = quantity; }

    public int State => stateId switch
    {
        StateId.EMPTY => 0,
        StateId.ONE => 1,
        StateId.FULL => 2,
        StateId.OVERFLOW => 3,
        _ => throw new InvalidOperationException()
    };

    Result ISession.Adjust(int change)
    {
        int before = State;
        units = change;
        calls = payload = 0;
        DispatchEvent(EventId.ADJUST);
        return new(State, State != before, calls, payload);
    }
}
