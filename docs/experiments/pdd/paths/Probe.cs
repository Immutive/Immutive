using ConfigurationEditor;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

bool relaxed = args[0] == "relaxed";
static void Require(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
}
static Draft Make(int cap, int x, int y) => new(new(1, cap), [new(41, "A", x), new(7, "B", y)]);
var cPath = StructurePath.Root.AppendMember("Pool").AppendMember("Capacity");
var qPath = StructurePath.Root.AppendMember("Queues");
var aPath = qPath.AppendKey(41).AppendMember("Slots");
var bPath = qPath.AppendKey(7).AppendMember("Slots");
string Id(StructurePath p) => p.Equals(cPath) ? "C" : p.Equals(aPath) ? "A" :
    p.Equals(bPath) ? "B" : throw new InvalidOperationException("Unknown target");
string Trace(SettingsIssue issue) => issue.Code + "/" + string.Join("+", issue.Rule!.Members)
    + "/" + string.Concat(issue.Paths.Select(Id));

// Independent reference for exactly two distinct rows with valid names and 1..64 slots.
int n = 0, accepted = 0, absolute = 0;
foreach (int cap in new[] { 63, 64, 65 })
for (int x = 1; x <= 64; x++)
for (int y = 1; y <= 64; y++)
{
    var draft = Make(cap, x, y);
    var (value, issues) = Settings.Evaluate(draft);
    bool expected = cap <= 64 && x + y <= cap;
    Require((value != null) == expected && (PlainSettings.Accept(draft) != null) == expected, "Acceptance");
    if (value is not null)
    {
        Require(value.Pool.Allocated == x + y && value.Pool.Capacity == cap &&
            value.Pool.Minimum == 1 && value.Queues.SequenceEqual(draft.Queues), "Accepted contents");
        accepted++;
    }
    bool hasRange = issues.Any(i => i.Rule?.Members is ["Allocated"] &&
        i.Code == "RangeAttribute" && i.Paths.SequenceEqual([aPath, bPath]));
    Require(hasRange == (!relaxed && x + y > 64), "Allocated targets");
    if (hasRange) absolute++;
    n++;
}
Console.WriteLine($"pairs={n} accepted={accepted} acceptance mismatches=0 Allocated range/AB={absolute}");

void Check(int cap, int x, int y, string expected)
{
    var (value, issues) = Settings.Evaluate(Make(cap, x, y));
    var trace = string.Join(",", issues.Select(Trace));
    Require(value is null && trace == expected, $"Trace {trace} != {expected}");
    Console.WriteLine($"Rejected C={cap} A={x} B={y} {trace}");
}
const string total = "Total/Allocated+Capacity/CAB";
const string allocated = "RangeAttribute/Allocated/AB";
var above = relaxed ? total : allocated + "," + total;
Check(64, 33, 32, above);
Check(64, int.Parse(args[1]), int.Parse(args[2]), above);
Check(65, 33, 32, "RangeAttribute/Capacity/C" + (relaxed ? "" : "," + allocated));
Check(63, 32, 32, total);

// Model the web callback's refusal with Settings.Evaluate. Never perform a real save.
var original = Make(64, 32, 32);
var edit = Draft.StructureSchema.BeginEdit(original);
edit.ValidateWith(f => DraftRules.Validate(f, true));
int calls = 0;
Task<Draft?> Save(Draft candidate, CancellationToken token)
{
    calls++;
    return Task.FromResult(Settings.Evaluate(candidate).Value is null ? null : candidate);
}
edit.Fields.Queues.ByKey(41).Slots.Set(33);
var targets = new[] { 41, 7 }.Select(k => edit.Fields.Queues.ByKey(k).Slots.Problem("").Target);
Require(edit.Problems.Select(p => p.Target).SequenceEqual(relaxed ? [] : targets) &&
    edit.Problems.All(p => p.Code == "RangeAttribute" && p.Message.Contains("65 枠")), "Draft targets");
Console.WriteLine($"Draft target count={edit.Problems.Count} message={edit.Problems.FirstOrDefault()?.Message ?? "-"}");
Require(!await edit.CommitAsync(Save) && calls == (relaxed ? 1 : 0) && edit.HasChanges &&
    edit.Original == original && edit.Fields.Queues.ByKey(41).Slots.Value == 33, "Rejected draft");
Console.WriteLine($"Invalid commit refused, callback calls={calls}, original retained");
edit.Revert();
Require(!edit.HasChanges && !edit.Problems.Any() && edit.Fields.Queues.ByKey(41).Slots.Value == 32, "Revert");
edit.Fields.Queues.ByKey(41).Slots.Set(33);
edit.Fields.Queues.ByKey(7).Slots.Set(31);
Require(edit.Problems.Count == 0 && await edit.CommitAsync(Save) && !edit.HasChanges &&
    edit.Original.Queues.SequenceEqual(Make(64, 33, 31).Queues) &&
    original.Queues.SequenceEqual(Make(64, 32, 32).Queues), "Repair");
Console.WriteLine("Revert 32+32 and corrected commit 33+31: passed");

try
{
    await Checks.Run(); // Existing controls, unchanged.
    Require(!relaxed, "Existing checks missed the relaxed declaration");
}
catch (InvalidOperationException e) when (relaxed && e.Message == "Distinct paths for two range errors at 65")
{
    Console.WriteLine("Existing checks caught the mutation: " + e.Message);
}
