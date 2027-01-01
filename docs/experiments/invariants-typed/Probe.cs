using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Immutive.Invariants;
using Immutive.SemanticsAnalysis;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var assembly = Assembly.GetExecutingAssembly();
var analysis = new AnalysisSession(implementation: File.ReadAllBytes(assembly.Location));

// These fixed fixtures have ordinary generated factories. Observe only acceptance
// and violations. Never use a representative as the identity of an order to save.
long[]? Representatives(Type model, string field, UInt128 expectedTrue)
{
    var property = model.GetProperty(field)!;
    if (property.PropertyType != typeof(long) || property.IsDefined(typeof(ValidationAttribute), true))
        return null;
    var readers = (from method in model.GetMethods(BindingFlags.Static | BindingFlags.Public |
                                                   BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                   let rule = method.GetCustomAttribute<InvariantAttribute>()
                   where rule != null && rule.Members.Contains(field)
                   select (method, rule)).ToArray();
    if (readers.Length != 1 || readers[0].rule.Members.Count != 1) return null;
    var predicate = readers[0].method;
    string key = $"{model.FullName}.{predicate.Name}";
    var summary = analysis.AnalyzePredicate(key);
    if (!summary.Complete || summary.Kind != WordKind.Int64 || summary.RequiredInitialization != null) return null;
    var yes = summary.Count(PredicateOutcome.True);
    var no = summary.Count(PredicateOutcome.False);
    var overflow = summary.Count(PredicateOutcome.Overflow);
    Console.WriteLine($"{key} true={yes} false={no} overflow={overflow}");
    if (overflow != 0) return null;
    if (yes + no != (UInt128.One << 64) || yes != expectedTrue) throw new Exception(key);

    var samples = new List<long>();
    foreach (var outcome in new[] { PredicateOutcome.True, PredicateOutcome.False })
    {
        var condition = summary.Condition(outcome);
        if (condition.Count == 0) continue;
        if (!condition.TryGetExample(out long n) || summary.Classify(n) != outcome ||
            (bool)predicate.Invoke(null, [n])! != (outcome == PredicateOutcome.True))
            throw new Exception($"Unconfirmed example for {key}");
        samples.Add(n);
    }
    return samples.ToArray();
}

foreach (var (type, name, count) in new[] {
    (typeof(Quote), "OrderId", (UInt128)long.MaxValue),
    (typeof(Meter), "Offset", (UInt128)2),
    (typeof(Rejected), "OrderId", (UInt128)0) })
{
    var values = Representatives(type, name, count) ?? throw new Exception(type.Name);
    Console.WriteLine($"GRID {type.Name} {name}={string.Join(",", values)}");
}
if (Representatives(typeof(Shared), "OrderId", 0) != null ||
    Representatives(typeof(Risky), "OrderId", 0) != null ||
    analysis.AnalyzePredicate("Quote.Credit").Complete)
    throw new Exception("Cannot compress a shared, throwing or unsupported rule.");
Console.WriteLine("Skipped Shared, Risky and mixed Credit");

[GenerateInvariantFactory]
public sealed partial class Rejected
{
    public long OrderId { get; }
    [Invariant(nameof(OrderId))] static bool Never(long id) => id > 0 && id < 0;
}

[GenerateInvariantFactory]
public sealed partial class Shared
{
    public long OrderId { get; }
    [Invariant(nameof(OrderId))] static bool Registered(long id) => id > 0;
    [Invariant(nameof(OrderId))] static bool Selected(long id) => id == 4_000_000_001L;
}

[GenerateInvariantFactory]
public sealed partial class Risky
{
    public long OrderId { get; }
    [Invariant(nameof(OrderId))] static bool Next(long id) => checked(id + 1L) > 0;
}
