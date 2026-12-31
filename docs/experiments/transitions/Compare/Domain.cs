// This machine has no accepted self-loop. Every accepted move requests one
// signed change. Calls describes a plan, never a delivery to an external system.
readonly record struct Result(int State, bool Accepted, int Calls = 0, int Payload = 0);

interface ISession
{
    int State { get; }
    Result Adjust(int units);
}

enum Engine { Hand, Immutive, Stateless, StateSmith }

static class Domain
{
    public static ISession Start(Engine engine, bool bypass = false) => engine switch
    {
        Engine.Hand => new Hand(bypass),
        Engine.Immutive => new Existing(bypass),
        Engine.Stateless => new Fluent(bypass),
        Engine.StateSmith => Stock.Make(bypass),
        _ => throw new ArgumentException()
    };

    public static readonly int[] Inputs = [-3, -2, -1, 0, 1, 2, 3];
    public static readonly int[] Mix = [-1, 0, 1, 1, 1, -2, 2, -1, 2, -1, 3, -3];
    public static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Unexpected conformance result.");
    }

    // Allowed inventory after a command, from a separate table. A dash means
    // no change, no plan. Determine effect contents from the observed endpoints.
    private static readonly string[] Targets = ["----12-", "--0-2--", "-01----"];

    public static Result Expected(int state, int units)
    {
        char target = Targets[state][units + 3];
        if (target == '-') return new(state, false);
        int next = target - '0';
        return new(next, true, 1, next - state);
    }
}
