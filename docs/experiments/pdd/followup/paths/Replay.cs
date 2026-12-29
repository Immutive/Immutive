using BusinessDataManagement;
using ConfigurationEditor;
using System.Diagnostics;
using System.Text.Json;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;
using C = ConfigurationEditor;
using O = BusinessDataManagement;
using P = Immutive.StructuralView.StructurePath;

static void Require(bool condition, string reason)
{
    if (!condition) throw new InvalidOperationException(reason);
}

bool reroute = args[0] == "reroute";
int[] witness = args.Skip(1).Select(int.Parse).ToArray();
Require(witness is [>=4 and <=12, _, 1, 1] && witness[0] == witness[1], "Unexpected solver input");
int cap = witness[0], a = witness[1], b = witness[2], c = witness[3];
var cases = new List<object>();
var cost = new List<object>();
static P Pool(string name) => P.Root.AppendMember("Pool").AppendMember(name);
static P Row(string table, int key, string name) => P.Root.AppendMember(table).AppendKey(key).AppendMember(name);
static P Slots(int key) => Row("Queues", key, "Slots");
static P Units(int key) => Row("Lines", key, "Quantity");
static bool Read(P _) => true;
// Experimental access rule. Product substitution is not an allowed order repair.
static bool Write(P path) => path.LastSegment?.MemberId != "Product";

static double Microseconds(Func<int> work, int count)
{
    int stamp = 0;
    var samples = new List<double>();
    for (int repeat = -1; repeat < 7; repeat++)
    {
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++) stamp += work();
        if (repeat >= 0) samples.Add(Stopwatch.GetElapsedTime(start).TotalMicroseconds / count);
    }
    Require(stamp > 0, "Empty control");
    return Math.Round(samples.Order().ElementAt(3), 2);
}

// The resolver never sees the expected keys, member names, or model types.
// These independent checks use the known three-row fixture and the integer proof.
void Compare(string caseId, IEnumerable<StructureFieldInfo> metadata, IEditFields fields, IReadOnlyList<EditProblem> problems,
             string code, P[] expected, P[] expectedFixes, int max,
             Func<Locations> shadow, Func<bool> accept, Func<int> fullCheck)
{
    var index = new Locations(fields, metadata);
    var targets = index.Resolve(problems, Read) ?? throw new Exception("Unresolved target");
    Require(targets.SequenceEqual(expected) && problems.All(p => p.Code == code), caseId + " path");
    Require(index.Resolve(problems, p => !p.Equals(expected[^1])) is null, "Restricted path was disclosed");
    Require(index.Resolve([new EditProblem("", "Only text")], Read) is null, "Inferred location from text");
    var changes = shadow().SingleChanges(max, Write, accept);
    Require(changes.Keys.ToHashSet().SetEquals(expectedFixes), caseId + " wrong repair");
    bool allFixesReachable = changes.Keys.All(targets.Contains);
    Require(allFixesReachable == !reroute, caseId + " did not identify misrouting");
    Require(!accept(), "Shadow input was not restored");
    cases.Add(new { caseId, codes = string.Join("+", problems.Select(p => p.Code)),
        messages = problems.Select(p => p.Message), targets = string.Join(" ", targets.AsEnumerable()),
        fixes = string.Join(" ", changes.Select(pair => $"{pair.Key}={pair.Value}")) });
    if (caseId.EndsWith("initial"))
        cost.Add(new { caseId, fullCheckUs = Microseconds(fullCheck, 200),
            locateUs = Microseconds(() => new Locations(fields, metadata).Resolve(problems, Read)!.Length, 200),
            searchUs = Microseconds(() => shadow().SingleChanges(max, Write, accept).Count, 4) });
}

var configuration = new C.Draft(new(1, cap),
    [new(41, "A", a), new(7, "B", b), new(19, "C", c)]);
var setup = C.Draft.StructureSchema.BeginEdit(configuration);
setup.ValidateWith(f => C.DraftRules.Validate(f, true));
void InspectSetup(string step, int[] keys)
{
    Require(setup.TryBuild(out var input, out _), "Incomplete configuration");
    var (result, issues) = C.Settings.Evaluate(input);
    Require(result is null && issues is [{ Code: "Total", Rule.Members: ["Allocated", "Capacity"] }],
        "Unexpected configuration failure");
    P[] expected = [Pool(reroute ? "Minimum" : "Capacity"), ..keys.Select(Slots)];
    Require(issues.Single().Paths.SequenceEqual(expected), "Configuration trace");
    var test = C.Draft.StructureSchema.BeginEdit(input);
    bool Accepted() => test.TryBuild(out var copy, out _) && C.Settings.Accept(copy) != null;
    Compare("settings/" + step, C.Draft.StructureSchema.GetDescendants(), setup.Fields, setup.Problems, "Total", expected,
        [Pool("Capacity"), Slots(41)], 64, () => new Locations(test.Fields, C.Draft.StructureSchema.GetDescendants()), Accepted,
        () => C.Settings.Evaluate(input).Issues.Count);
    var fixes = new Locations(test.Fields, C.Draft.StructureSchema.GetDescendants())
        .SingleChanges(64, p => !p.Equals(Pool("Capacity")), Accepted);
    Require(fixes.Keys.SequenceEqual([Slots(41)]), "Capacity is read-only in this control");
}

InspectSetup("initial", [41, 7, 19]);
var stale = C.Settings.Evaluate(configuration).Issues.Single().Paths;
setup.Fields.Queues.Move(19, 0);
InspectSetup("moved", [19, 41, 7]);
setup.Fields.Queues.Remove(7);
InspectSetup("removed", [19, 41]);
var blocked = stale.Problems(setup.Fields, "Total", "do not expose");
Require(blocked is [{ Target: "?", Message: "" }] &&
    new Locations(setup.Fields, C.Draft.StructureSchema.GetDescendants()).Resolve(blocked, Read) == null, "Deleted row was rebound");
setup.Fields.Queues.ByKey(41).Slots.Set(a-1);
Require(setup.Problems.Count == 0 && setup.TryBuild(out var fixedSetup, out _) &&
    C.Settings.Accept(fixedSetup)?.Pool.Allocated == cap, "Configuration remained invalid");

var catalog = new O.Catalog([.. Enumerable.Range(1, O.Catalog.Size)
    .Select(i => new O.Product(i, "Item", 0, 1, cap + 1))]);
Require(O.Book.Empty.Add(catalog, 1, new("Earlier", [new(31, 1, 1)]), out var earlier) == null,
    "Initial independent reservation");
Require(earlier.Add(catalog, 2, new("Original", [new(51, 1, 2)]), out var book) == null,
    "Previous order");
var basis = book.Without(2);
var order = new O.Draft("Next", [new(41, 1, a), new(88, 2, 1), new(7, 1, b), new(19, 1, c)]);
var edit = O.Draft.StructureSchema.BeginEdit(order);
edit.ValidateWith(new O.Preview(catalog, basis).Validate);
void InspectOrder(string step, int[] keys)
{
    Require(edit.TryBuild(out var input, out _), "Incomplete order");
    string? error = book.WithOrder(catalog, 2, input, out var returned);
    Require(error != null && ReferenceEquals(book, returned) && returned.Reserved[1] == 3,
        "Rejected replacement changed the original");
    var test = O.Draft.StructureSchema.BeginEdit(input);
    bool Accepted() => test.TryBuild(out var copy, out _) && book.WithOrder(catalog, 2, copy, out _) == null;
    Compare("orders/" + step, O.Draft.StructureSchema.GetDescendants(), edit.Fields, edit.Problems, "Stock",
        [..keys.Select(k => Row("Lines", k, reroute ? "Product" : "Quantity"))], [Units(41)], 100,
        () => new Locations(test.Fields, O.Draft.StructureSchema.GetDescendants()), Accepted, () => book.WithOrder(catalog, 2, input, out _)!.Length);
}
InspectOrder("initial", [41, 7, 19]);
edit.Fields.Lines.Move(19, 0);
InspectOrder("moved", [19, 41, 7]);
edit.Fields.Lines.Remove(7);
InspectOrder("removed", [19, 41]);
var large = edit.Fields.Lines.ByKey(41).Quantity;
Require(!large.SetInput("-", _ => (false, 0)) && !edit.TryBuild(out _, out _) &&
    edit.Problems.Count == 0 && new Locations(edit.Fields, O.Draft.StructureSchema.GetDescendants()).Resolve(edit.Problems, Read) == null,
    "Absent diagnostics do not prove acceptance");
large.Set(a-1);
Require(edit.Problems.Count == 0 && edit.TryBuild(out var fixedOrder, out _) &&
    book.WithOrder(catalog, 2, fixedOrder, out var final) == null && final.Reserved[1] == cap+1 &&
    final.Reserved[2] == 1 && book.Reserved[1] == 3, "Order repair");
var customer = new O.Draft("Customer", [new(1, 1, 1)]);
var duplicate = book.Add(catalog, 2, customer, out _);
var invalid = book.Add(catalog, 3, customer with { Customer = " " }, out _);
Require(duplicate != null && duplicate == invalid, "Text-only ambiguity has changed");
Console.WriteLine(JsonSerializer.Serialize(new {
    cases, cost, checks = "6 rejected drafts, move/delete, hidden and stale targets, invalid text, " +
        "2 successful repairs, replacement rollback and shared refusal text passed"
}));
