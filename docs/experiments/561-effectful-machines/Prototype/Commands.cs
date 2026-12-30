using System.Collections.Immutable;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;

namespace Trial;

// The two ways to select rules share state validation, projection, Step, and execution.
public abstract class Definition<S,I,E> where S:notnull where I:notnull where E:notnull
{
    private readonly StateMachine<S,I,Intent<E>> machine;
    private protected readonly Func<S,bool>? isValid;
    private protected Definition(S initial, Func<S,bool>? isValid)
    {
        this.isValid = isValid;
        machine = new(initial, Decide, isValid);
    }

    public S Initial => machine.Initial;
    public StateMachine<S,I,Intent<E>> Compile() => machine;
    public StepResult<S,Intent<E>> Step(S state, I input) => machine.Step(state, input);
    public abstract IntentKind KindOf(I input);
    private protected abstract Decision<S,Intent<E>> Decide(S before, I input);

    private protected Decision<S,Intent<E>> Accept(S after, I input, Func<S,I,E>? effect)
    {
        ArgumentNullException.ThrowIfNull(after);
        if (effect != null && isValid != null && !isValid(after))
            return Decision<S,Intent<E>>.Reject("Invalid target state.");
        return Decision<S,Intent<E>>.Accept(after,
            effect is null ? Intent<E>.Local : Intent<E>.Send(effect(after, input)));
    }
}

// Closed rule table, open input values. No subtype search or registration precedence.
public sealed class Commands<S,I,E> : Definition<S,I,E> where S:notnull where I:class where E:notnull
{
    internal sealed record Case(Type Input, IntentKind Kind, Func<S,I,Decision<S,Intent<E>>> Apply);
    private readonly ImmutableArray<Case> cases;

    internal Commands(S initial, ImmutableArray<Case> cases, Func<S,bool>? isValid)
        : base(initial, isValid) => this.cases = cases;

    public Commands<S,I,E> On<T>(Func<S,T,bool> when, Func<S,T,S> next) where T:class,I =>
        Add(when, next, null);

    public Commands<S,I,E> On<T>(Func<S,T,bool> when, Func<S,T,S> next, Func<S,T,E> effect) where T:class,I =>
        Add(when, next, effect ?? throw new ArgumentNullException(nameof(effect)));

    private Commands<S,I,E> Add<T>(Func<S,T,bool> when, Func<S,T,S> next, Func<S,T,E>? effect) where T:class,I
    {
        ArgumentNullException.ThrowIfNull(when);
        ArgumentNullException.ThrowIfNull(next);
        if (!typeof(T).IsSealed || Find(typeof(T)) != null)
            throw new ArgumentException($"Expected one rule per concrete sealed type: {typeof(T).Name}");
        Func<S,I,E>? project = effect is null ? null : (s, i) => effect(s, (T)i);
        var kind = effect is null ? IntentKind.Local : IntentKind.Send;
        Case rule = new(typeof(T), kind, (s, i) => when(s, (T)i)
            ? Accept(next(s, (T)i), i, project) : Decision<S,Intent<E>>.Reject("Unavailable"));
        return new(Initial, cases.Add(rule), isValid);
    }

    private Case? Find(Type type)
    {
        foreach (var rule in cases)
            if (rule.Input == type) return rule;
        return null;
    }

    public override IntentKind KindOf(I input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Find(input.GetType())?.Kind ?? IntentKind.Invalid;
    }

    private protected override Decision<S,Intent<E>> Decide(S before, I input) =>
        Find(input.GetType())?.Apply(before, input) ??
            Decision<S,Intent<E>>.Reject("Unregistered command");

    public StateSpace<S,I,StepResult<S,Intent<E>>> Explore(IReadOnlyList<I> inputs,
        int maxStates, int maxTransitions = 100_000)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var missing = cases.Select(rule => rule.Input).ToHashSet();
        foreach (var input in inputs)
        {
            ArgumentNullException.ThrowIfNull(input);
            missing.Remove(input.GetType());
        }
        if (missing.Count > 0)
            throw new ArgumentException("Missing examples for " + string.Join(", ", missing.Select(t => t.Name)));
        return Compile().Explore(inputs, maxStates, maxTransitions);
    }
}
