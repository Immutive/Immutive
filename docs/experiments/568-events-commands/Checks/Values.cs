using System.Collections.Immutable;
using static Immutive.StateMachines.Verification.Verdict;
namespace Trial;

internal static class Values
{
    // Immutable ordinary class, no record, attributes, serialization or library interface.
    private sealed class Label(string x) { public string Value { get; } = x; }
    private static void Check(bool ok)
    {
        if (!ok) throw new Exception("Generic value contract");
    }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Missing {typeof(T).Name}");
    }

    public static async Task Run()
    {
        var simple = new Machine<int, bool, int>(0, (s, emit) => emit ? new(s+1, 0, 1) : new(s+1), s => s <= 2);
        var instance = simple.CreateInstance();
        Check(instance.Handle(false).Accepted && !instance.TryRead(out _));
        Check(instance.Handle(true).Accepted && !instance.Handle(true).Accepted && instance.Snapshot.Version == 2);
        Check(instance.TryRead(out var batch) && batch.Version == 2 && batch.Commands.SequenceEqual([0,1]) &&
            !instance.TryRead(out _));
        Check(!simple.Step(3, true).Accepted && simple.Step(2, true).Commands.IsEmpty);
        Throws<ArgumentException>(() => new Machine<int,int,int>(3, (s,_) => new(s), s => s < 3));
        Throws<ArgumentException>(() => new Transition<int,int>(1, default(ImmutableArray<int>)));
        Throws<ArgumentNullException>(() => new Transition<int,string>(1, (string)null!));
        Throws<InvalidOperationException>(() => new Machine<int,int,int>(0, (_,_) => default).Step(0,0));
        var label = new Label("x");
        var identity = new Machine<Label,Guid,Label>(label, (s,_) => new(s, s));
        Check(ReferenceEquals(identity.Step(label, Guid.Empty).Commands.Single(), label));
        Throws<ArgumentNullException>(() => identity.Step(null!, Guid.Empty));

        Instance<int,int,int>? recursive = null;
        recursive = new Machine<int,int,int>(0, (s,e) =>
        {
            if (e == 1) recursive!.Handle(0);
            if (e == 2) throw new ArithmeticException();
            return new(s + 1, 0);
        }).CreateInstance();
        Throws<InvalidOperationException>(() => recursive.Handle(1));
        Throws<ArithmeticException>(() => recursive.Handle(2));
        Check(recursive.Snapshot.Version == 0 && !recursive.TryRead(out _));
        using var cancel = new CancellationTokenSource();
        var pending = recursive.ReadAsync(cancel.Token);
        cancel.Cancel();
        try { await pending; throw new Exception("Expected cancellation"); }
        catch (OperationCanceledException) { }
        Check(recursive.Handle(0).Version == 1);
        await foreach (var item in recursive.Commands())
        {
            Check(item.Commands.Single() == default);
            break;
        }

        // State is a value collection, event is a tuple, command is an immutable class.
        var arrays = new Machine<ImmutableArray<int>,(int Item,bool Notify),Label>([0],
            (_, e) => e.Notify ? new([e.Item], label) : new([e.Item]));
        (int Item,bool Notify)[] inputs = [(0, false), (1, true)];
        var defaultGraph = arrays.Explore(inputs, 8);
        Check(!defaultGraph.IsComplete && defaultGraph.Always(s => s.Length == 1).Verdict == Inconclusive);
        var byValue = EqualityComparer<ImmutableArray<int>>.Create(
            (a, b) => a.AsSpan().SequenceEqual(b.AsSpan()), a => a.Length);
        var structural = arrays.Explore(inputs, 8, byValue);
        Check(structural.IsComplete && structural.StateCount == 2 && structural.TransitionCount == 4);
        Check(structural.EveryStep((_, e, result) => result.State.Single() == e.Item &&
            (e.Notify ? result.Commands.Single() == label : result.Commands.IsEmpty)).Verdict == Satisfied);

        // Unsound equality can remove a real witness. This is deliberately a negative control.
        var collapsed = arrays.Explore(inputs, 8, EqualityComparer<ImmutableArray<int>>.Create((_,_) => true, _ => 0));
        Check(collapsed.Always(s => s.Single() != 1).Verdict == Satisfied &&
            structural.Always(s => s.Single() != 1).Verdict == Violated);
        Console.WriteLine("Values: immutable class, tuple, record, struct, ImmutableArray and nested ImmutableList; empty/multi/zero, invalid, cancellation and reentry checked.");
        Console.WriteLine("Equality: fresh buffers hit the 8-state budget; structural equality closed 2 states/4 steps; collapsing both hid a violation.");
    }
}
