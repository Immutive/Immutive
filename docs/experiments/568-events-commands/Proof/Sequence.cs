using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using Immutive.Invariants;
using Trial;

namespace Proof;

// An isolated identifier model. Not the complete definitions in Examples/.
[GenerateInvariantFactory(GenerateRules = true)]
public sealed partial record Issued
{
    [Range(0, int.MaxValue)] public int Id { get; }
}

[GenerateInvariantFactory(GenerateRules = true)]
public sealed partial record Request
{
    [Range(1, int.MaxValue)] public int Id { get; }
}

[GenerateInvariantFactory(GenerateRules = true)]
public sealed partial record Dispatch
{
    [Range(1, int.MaxValue)] public int Id { get; }
}

// One guarded transition. Always compute both raw candidates before either factory.
internal sealed record Rule(int Initial,
    Expression<Func<Issued, Request, bool>> Guard,
    Expression<Func<Issued, Request, int>> Next,
    Expression<Func<Issued, Request, int>> Command)
{
    public static readonly Rule Increasing = new(0,
        (s, e) => s.Id < e.Id, (s, e) => e.Id, (s, e) => e.Id);

    // A stricter variant to exercise checked arithmetic and short-circuiting.
    public static readonly Rule Sequence = new(0,
        (s, e) => s.Id < int.MaxValue && checked(s.Id + 1) == e.Id,
        (s, e) => e.Id,
        (s, e) => checked(s.Id + 1));

    internal Machine<Issued, Request, Dispatch> Compile()
    {
        var accepts = Guard.Compile();
        var next = Next.Compile();
        var command = Command.Compile();
        return new(Issued.Create(Initial), (s, e) =>
        {
            if (!accepts(s, e)) return Transition<Issued, Dispatch>.Reject("guard");
            int n = next(s, e), c = command(s, e);
            if (!Issued.TryCreate(n, out var after, out _))
                return Transition<Issued, Dispatch>.Reject("state");
            if (!Dispatch.TryCreate(c, out var send, out _))
                return Transition<Issued, Dispatch>.Reject("command");
            return new(after, send);
        });
    }
}
