using Immutive.Invariants;
using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using static Immutive.Invariants.InvariantQuery;

static void Require(bool ok)
{
    if (!ok) throw new InvalidOperationException();
}
static string Codes(IEnumerable<Violation> v) => string.Join(",", v.Select(x => x.Code));
static string Preview<T>(IReadOnlyList<InvariantRule<T>> rules, T input, string[] provided) where T : struct =>
    string.Join(",", rules.Where(r => r.Members.All(provided.Contains) && r.IsSatisfied(input) == false).Select(r => r.Code));

int missed = 0, premature = 0, cases = 0;
foreach (int? q in new int?[] { null, 0, 1, 39, 41, 101 })
foreach (int? s in new int?[] { null, 0, 40 })
foreach (int? b in new int?[] { null, 0, 15548 })
{
    var input = new Order.Input(q ?? 0, s ?? 0, b ?? 0);
    var known = new List<string>();
    if (q.HasValue) known.Add(nameof(Order.Quantity));
    if (s.HasValue) known.Add(nameof(Order.Stock));
    if (b.HasValue) known.Add(nameof(Order.Budget));
    var expected = Preview(Order.Rules, input, [.. known]);
    var all = input.Evaluate();
    if (expected != Codes(all.Violations)) missed++;
    if (known.Count < 3 && all.Model != null) premature++;
#if CANDIDATE
    var p = new Order.Partial();
    if (q.HasValue) p = p with { Quantity = q.Value };
    if (s.HasValue) p = p with { Stock = s.Value };
    if (b.HasValue) p = p with { Budget = b.Value };
    var result = p.Evaluate();
    Require(result.Missing.Count == 3 - known.Count && Codes(result.Violations) == expected);
    Require((result.Model != null) == (known.Count == 3 && all.Model != null));
#endif
    cases++;
}
Console.WriteLine($"Order {cases}, different diagnostics with placeholders {missed}, premature {premature}");
missed = premature = cases = 0;
foreach (var a in new (bool has,int? val)[] { default, (true,null), (true,0), (true,9), (true,65) })
foreach (int? c in new int?[] { null, 0, 8, 64 })
foreach (var n in new (bool has,string? val)[] { default, (true,null), (true,""), (true,"abc") })
{
    var input = new Pool.Input(a.val, c ?? 0, n.val);
    var known = new List<string>();
    if (a.has) known.Add(nameof(Pool.Allocated));
    if (c.HasValue) known.Add(nameof(Pool.Capacity));
    if (n.has) known.Add(nameof(Pool.Name));
    var expected = Preview(Pool.Rules, input, [.. known]);
    var all = input.Evaluate();
    if (expected != Codes(all.Violations)) missed++;
    if (known.Count < 3 && all.Model != null) premature++;
#if CANDIDATE
    var p = new Pool.Partial();
    if (a.has) p = p with { Allocated = a.val };
    if (c.HasValue) p = p with { Capacity = c.Value };
    if (n.has) p = p with { Name = n.val };
    var result = p.Evaluate();
    Require(result.Missing.Count == 3 - known.Count && Codes(result.Violations) == expected);
    Require((result.Model != null) == (known.Count == 3 && all.Model != null));
#endif
    cases++;
}
Console.WriteLine($"Pool {cases}, different diagnostics with placeholders {missed}, premature {premature}");
var errors = new Pool.Input(0,8,"abc").Evaluate().Violations;
Require(errors.Count == 2 && errors[0].Code == errors[1].Code && errors[0].Members.SequenceEqual(errors[1].Members));
#if CANDIDATE
Require(errors[0].DeclaredRange == (1,64) && errors[1].DeclaredRange is null);
Require(Order.Rules[0].DeclaredRange == (1,100));
#endif
// A typed expression as a single source for both the predicate and its analysis.
var f = BindPrice(Order.Condition, 395).Compile(preferInterpretation: true);
int different = 0, wide = 0;
static Expression<Func<int,int,bool>> BindPrice(Expression<Func<int,int,long,bool>> source, long price)
{
    // Keep lifted operators, conversions, short circuit and checked nodes. Do not execute arbitrary methods.
    var body = new Substitute(source.Parameters[2], Expression.Constant(price)).Visit(source.Body);
    return Expression.Lambda<Func<int,int,bool>>(body, source.Parameters.Take(2));
}
foreach (int q in new[]{0,1,3,39,41,int.MaxValue})
foreach (int b in new[]{0,15548,int.MaxValue})
{
    bool expected = q != 0 && q * 395L <= b && b / q >= 395;
    Require(f(q,b) == expected && Order.Rules.Single(x=>x.Code=="Budget").IsSatisfied(new(q,40,b)) == expected);
    if (unchecked(q * 395) <= b != (q * 395L <= b)) wide++;
    different++;
}
Expression<Func<int,int>> check = q => checked(q * 395);
try { check.Compile(true)(int.MaxValue); Require(false); } catch (OverflowException) {}
Expression<Func<int?,bool>> lifted = a => a <= 64;
Require(!lifted.Compile(true)(null) && Pool.Rules[0].IsSatisfied(new(null,8,"abc")) == true);
Console.WriteLine($"Typed checks {different}, differences on narrowing {wide}, checked overflow and lifted null verified");
// Range is a necessary condition for non-null integers only. A bounded search
// proves individual matches. It does not turn their convex hull into a domain.
static (string Precision, int[] Accepted) Inspect(int budget)
{
    var scan = Scan(Integers(1,100,41), q => new Order.Input(q,40,15548).Evaluate().Model,budget);
    return (scan.IsComplete ? "Exact" : scan.Matches.Count > 0 ? "Subset" : "Unknown",
        scan.Matches.Select(x=>x.Input).ToArray());
}
Require(Inspect(3) is ("Unknown", []) && Inspect(4) is ("Subset", [39]));
Require(Inspect(100).Precision == "Exact" && !Inspect(100).Accepted.Contains(4));
var exact = Scan(Integers(1,100), q => new Order.Input(q,40,15548).Evaluate().Model,100);
Require(exact.IsComplete && exact.Matches.Select(m=>m.Input).SequenceEqual(Enumerable.Range(1,13).Select(i=>3*i)));
foreach (var count in new[]{3,4})
{
    var r = Scan(Integers(1,100,41), q => new Order.Input(q,40,15548).Evaluate().Model,count);
    Require(!r.IsComplete && r.IsFeasible == (count == 3 ? (bool?)null : true));
}
var pool = Scan(Integers(1,64), a => new Pool.Input(a,8,"abc").Evaluate().Model,64);
Require(pool.IsComplete && pool.Matches.Select(m=>m.Input).SequenceEqual(Enumerable.Range(1,8)));
Console.WriteLine($"Order exact {exact.Matches.Count}, holes inside hull {39-3+1-exact.Matches.Count}, Pool exact {pool.Matches.Count}");
#if CANDIDATE
Console.WriteLine("Candidate parity verified");
#endif

#if CANDIDATE
[GenerateInvariantFactory(GenerateRules = true, GeneratePartial = true)]
#else
[GenerateInvariantFactory(GenerateRules = true)]
#endif
sealed partial class Order
{
    [Range(1,100)] public int Quantity { get; }
    public int Stock { get; }
    public int Budget { get; }
    [Invariant(nameof(Quantity),nameof(Stock))]
    static bool Available(int q,int s) => q <= s;
    public static readonly Expression<Func<int,int,long,bool>> Condition = (q,b,price) => q != 0 && q * price <= b && b/q >= price;
    static readonly Func<int,int,long,bool> Test = Condition.Compile(preferInterpretation:true);
    [Invariant(nameof(Quantity),nameof(Budget), Code="Budget")]
    static bool Affordable(int q,int b) => Test(q,b,395);
    [Invariant(nameof(Quantity))]
    static bool Pack(int q) => q % 3 == 0;
}

#if CANDIDATE
[GenerateInvariantFactory(GenerateRules = true, GeneratePartial = true)]
#else
[GenerateInvariantFactory(GenerateRules = true)]
#endif
sealed partial class Pool
{
    [Range(1,64)] public int? Allocated { get; }
    [Range(1,64)] public int Capacity { get; }
    public string Name { get; }
    [Invariant(nameof(Allocated), Code="RangeAttribute")]
    static bool Nonzero(int? a) => a != 0;
    [Invariant(nameof(Allocated),nameof(Capacity))]
    static bool Fits(int? a,int c) => a is null || a <= c;
    [Invariant(nameof(Name))]
    static bool Named(string n) => n.Length > 0;
}

sealed class Substitute(ParameterExpression input, ConstantExpression value) : ExpressionVisitor
{
    protected override Expression VisitParameter(ParameterExpression node) => input == node ? value : node;
}
