using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;

namespace Trial;

public enum IntentKind { Invalid, Local, Send }

// Do not use null or default(E) as the discriminator: zero can be a legitimate command.
public readonly record struct Intent<E> where E : notnull
{
    public IntentKind Kind { get; }
    internal readonly record struct Body(E Value);
    [JsonInclude] internal Body? Payload { get; }
    [JsonIgnore] public E Value => Kind == IntentKind.Send ? Payload!.Value.Value :
        throw new InvalidOperationException("No outgoing effect.");

    [JsonConstructor]
    internal Intent(IntentKind kind, Body? payload)
    {
        if (kind is not (IntentKind.Local or IntentKind.Send) ||
            (kind == IntentKind.Send && payload is not { Value: not null }) ||
            (kind == IntentKind.Local && payload.HasValue))
            throw new ArgumentException("Invalid plan.");
        (Kind, Payload) = (kind, payload);
    }

    public static Intent<E> Local => new(IntentKind.Local, default);
    public static Intent<E> Send(E value) => new(IntentKind.Send, new Body(value));
    public override string ToString() => Kind.ToString();
}

public static class Machine
{
    public static Commands<S,I,E> Commands<S,I,E>(S initial, Func<S,bool>? isValid = null)
        where S : notnull where I : class where E : notnull => new(initial, ImmutableDictionary<Type,Commands<S,I,E>.Case>.Empty, isValid);

    public static Spec<S,I,E> Define<S,I,E>(S initial, Func<S,bool>? isValid = null)
        where S : notnull where I : struct, Enum where E : notnull => new(initial, [], isValid);
}

// One rule per named input, optionally guarded. No mutation after publication.
// We can inspect the command and intent kind, not the body of a C# delegate.
public sealed class Spec<S,I,E> : Definition<S,I,E> where S : notnull where I : struct, Enum where E : notnull
{
    internal sealed record Rule(I Input, IntentKind Kind, Func<S,Decision<S,Intent<E>>> Apply);
    private readonly ImmutableArray<Rule> rules;
    private static readonly ImmutableArray<I> alphabet = [.. Enum.GetValues<I>()];

    internal Spec(S initial, ImmutableArray<Rule> rules, Func<S,bool>? isValid) : base(initial, isValid)
    {
        if (alphabet.IsEmpty || typeof(I).IsDefined(typeof(FlagsAttribute), false) ||
            alphabet.Distinct().Count() != alphabet.Length)
            throw new ArgumentException("Declare a nonempty enum without aliases or flags.");
        this.rules = rules;
    }

    public IReadOnlyList<I> Inputs => alphabet;

    public Spec<S,I,E> On(I input, Func<S,bool> when, Func<S,S> next) =>
        Guarded(input, when, next, null);

    public Spec<S,I,E> On(I input, Func<S,bool> when, Func<S,S> next, Func<S,E> effect) =>
        Guarded(input, when, next, effect ?? throw new ArgumentNullException(nameof(effect)));

    private Spec<S,I,E> Guarded(I input, Func<S,bool> when, Func<S,S> next, Func<S,E>? effect)
    {
        ArgumentNullException.ThrowIfNull(when);
        ArgumentNullException.ThrowIfNull(next);
        Func<S,I,E>? projection = effect is null ? null : (s, _) => effect(s);
        return Add(new(input, Kind(effect), s => when(s)
            ? Accept(next(s), input, projection) : Decision<S,Intent<E>>.Reject("Unavailable")));
    }

    // For decisions that must construct a valid value just once (e.g. Invariants).
    public Spec<S,I,E> On(I input, Func<S,Decision<S>> change) => Checked(input, change, null);

    public Spec<S,I,E> On(I input, Func<S,Decision<S>> change, Func<S,E> effect) =>
        Checked(input, change, effect ?? throw new ArgumentNullException(nameof(effect)));

    private Spec<S,I,E> Checked(I input, Func<S,Decision<S>> change, Func<S,E>? effect)
    {
        ArgumentNullException.ThrowIfNull(change);
        var local = new StateMachine<S,I>(Initial, (s, _) => change(s));
        Func<S,I,E>? projection = effect is null ? null : (s, _) => effect(s);
        return Add(new(input, Kind(effect), before =>
        {
            var result = local.Step(before, input);
            return result.Accepted ? Accept(result.State, input, projection) :
                Decision<S,Intent<E>>.Reject(result.Error!);
        }));
    }

    private static IntentKind Kind(Func<S,E>? effect) => effect is null ? IntentKind.Local : IntentKind.Send;

    private Spec<S,I,E> Add(Rule rule)
    {
        if (!alphabet.Contains(rule.Input)) throw new ArgumentOutOfRangeException(nameof(rule.Input));
        if (Find(rule.Input) != null) throw new ArgumentException($"Already defined: {rule.Input}");
        return new(Initial, rules.Add(rule), isValid);
    }

    private Rule? Find(I input)
    {
        foreach (var rule in rules)
            if (EqualityComparer<I>.Default.Equals(rule.Input, input)) return rule;
        return null;
    }

    // A missing rule must be distinguishable from a locally accepted input.
    public override IntentKind KindOf(I input) => Find(input)?.Kind ?? IntentKind.Invalid;

    private protected override Decision<S,Intent<E>> Decide(S before, I input) =>
        Find(input)?.Apply(before) ?? Decision<S,Intent<E>>.Reject("Unavailable");

    public IEnumerable<I> Enabled(S state) => Inputs.Where(i => Step(state, i).Accepted);
    public StateSpace<S,I,StepResult<S,Intent<E>>> Explore(int maxStates, int maxTransitions = 100_000) =>
        Compile().Explore(Inputs, maxStates, maxTransitions);
}
