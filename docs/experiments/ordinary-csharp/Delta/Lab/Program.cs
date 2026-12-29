using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using static Guard;

var methods = typeof(Rules).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly);
int accepted = 0, comparisons = 0;
foreach (var method in methods)
{
    var capture = typeof(Derived).GetMethod(method.Name, BindingFlags.NonPublic | BindingFlags.Static)!;
    if (method.ReturnType == typeof(bool)) Check<bool>(method, capture);
    else Check<int>(method, capture);
}

void Check<T>(MethodInfo method, MethodInfo factory) where T : unmanaged, IEquatable<T>
{
    var full = method.CreateDelegate<Func<ImmutableList<Line>, T>>();
    var capture = factory.CreateDelegate<Func<ImmutableList<Line>, Index<T>>>();
    bool optimize = method.Name is not ("Clock" or "Risk" or "External" or "CheckedProduct" or "Prefix" or "Position" or "Alternate" or "ByIndex");
    Require(capture([]).Recognized == optimize, method.Name);
    if (optimize) accepted++;
    if (method.Name == "Clock") return; // deliberately nondeterministic
    var witnessFactory = typeof(Derived).GetMethod("First" + method.Name, BindingFlags.NonPublic | BindingFlags.Static);
    var witness = witnessFactory?.CreateDelegate<Func<ImmutableList<Line>,First>>();
    Require((witness != null) == (optimize && typeof(T) == typeof(bool)), method.Name);
    var rng = new Random(407);
    int[] values = [int.MinValue, -60_000, -1, 0, 1, 2, 9_999, 10_000, 20_000, int.MaxValue];
    Line RandomLine() => new(values[rng.Next(values.Length)], rng.Next(-2, 3), rng.Next(2) != 0, rng.Next());
    void Match(ImmutableList<Line> rows, Index<T> index)
    {
        static (T, Type?) Outcome(Func<T> call)
        {
            try { return (call(), null); }
            catch (Exception e) when (e is OverflowException or DivideByZeroException or ArgumentNullException or NullReferenceException)
            { return (default, e.GetType()); }
        }
        Require(Outcome(() => full(rows)).Equals(Outcome(() => index.Value)), method.Name);
        comparisons++;
    }
    Match(null!, capture(null!));
    for (int n = 0; n <= 32; n++)
    {
        var rows = Enumerable.Range(0,n).Select(_ => RandomLine()).ToImmutableList();
        var view = capture(rows);
        Match(rows,view);
        var first = witness?.Invoke(rows);
        if (first is { } firstHit) Require(firstHit.Value.Equals(full(rows)));
        var original = view;
        for (int edit = 0; n > 0 && edit < 24; edit++)
        {
            int i = rng.Next(n);
            var line = edit % 3 == 0 ? rows[i] with { Memo = rng.Next() } : RandomLine();
            rows = rows.SetItem(i,line);
            view = view.SetItem(i,line);
            first = first?.SetItem(i,line);
            if (first is { } hit) Require(hit.Value.Equals(full(rows)));
            Match(rows,view);
            Match(original.Rows,original);
        }
    }
}

// Unsafe optimizations have observably different answers on these inputs.
var over = Derived.SumDirect([new(int.MaxValue,1,true,0),new(1,0,true,0),new(-1,1,true,0)]);
Require(!over.CanReuse);
Throws<OverflowException>(() => _ = over.Value);
Require(!Derived.SumLoop(over.Rows).CanReuse);
Require(Derived.SumLoop(over.Rows).Value == Rules.SumLoop(over.Rows));
var reordered = Derived.SumDirect([over.Rows[0],over.Rows[2],over.Rows[1]]);
Require(!reordered.CanReuse && reordered.Value == int.MaxValue);
var recovered = over.SetItem(0,new(0,1,true,0));
Require(recovered.CanReuse && recovered.Value == 0);
var risk = Derived.Risk([new(0,0,true,0),new(0,0,false,0)]);
Require(risk.Value);
Throws<DivideByZeroException>(() => _ = risk.SetItem(0,new(0,0,false,0)).Value);
var external = Derived.External([new(1,0,true,0)]);
Require(external.Value == 1);
Settings.Minimum = 100;
Require(external.Value == 0);
Settings.Minimum = 0;
Console.WriteLine($"Delta {accepted}/{methods.Length} generated reductions; {comparisons} direct comparisons. " +
    $"State={Unsafe.SizeOf<Index<int>>()} B, witness={Unsafe.SizeOf<First>()} B incl. input root and shared delegate references.");
// Check repeated reads, a failed update, forks, missed edits and a mutable fallback.
ImmutableList<Line> root = [new(12_000,1,true,0),new(3,0,false,0)];
Require(Cart.Count(root) == 1);
using (var session = new Session())
{
    Require(Cart.Count(root) == 1 && Cart.Count(root) == 1 && Cart.Any(root) && Cart.Sum(root) == 12_000);
    var edited = Cart.Edit(root,0,new(1,2,false,1));
    Throws<ArgumentOutOfRangeException>(() => Cart.Edit(root,2,root[0]));
    Require(Cart.Count(edited) == 0 && !Cart.Any(edited) && Cart.Sum(edited) == 0);
    Require(session.Captures == 3 && session.Hits == 1 && session.Deltas == 3, "expected interception");
    var fork = Cart.Edit(root,1,root[0]);
    Require(Cart.Count(fork) == 2 && session.Captures == 4);
    var missed = Cart.Edit(Cart.Edit(fork,0,root[1]),1,root[1]);
    Require(Cart.Count(missed) == 0 && session.Captures == 5);
    var elsewhere = missed.SetItem(0,root[0]);
    Require(Cart.Count(elsewhere) == 1 && session.Captures == 6);
    Require(Cart.External(root) == 2);
    Settings.Minimum = 20_000;
    Require(Cart.External(root) == 0 && session.Captures == 6);
    Settings.Minimum = 0;
    Throws<OverflowException>(() => _ = Cart.Sum(over.Rows));
    var repaired = Cart.Edit(over.Rows,0,root[1]);
    Require(Cart.Sum(repaired) == 0 && session.Deltas == 4);
    Console.WriteLine($"Cart: captures={session.Captures}, hits={session.Hits}, deltas={session.Deltas}");
}
Require(Session.Current is null && Cart.Count(root) == 1);
if (args.Contains("--bench")) Bench.Run();

internal static class Guard
{
    public static void Require(bool ok, string message = "Unexpected outcome")
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    public static void Throws<T>(Action call) where T : Exception
    {
        try { call(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T)}");
    }
}
