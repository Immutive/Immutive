using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Immutive.Invariants;
using InvariantsContracts;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

static void CheckViolations(IReadOnlyList<Violation> actual, List<string> expected)
{
    var entries = actual.Select(v => $"{v.Code}:{string.Join(",", v.Members)}").ToArray();
    Check(entries.SequenceEqual(expected), $"Expected [{string.Join(";", expected)}], got [{string.Join(";", entries)}]");
}

var type = typeof(DeliveryWindow);
Check(type.GetConstructors().Length == 0 &&
    type.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance) is [{ IsPrivate: true }] &&
    type.GetProperties().All(p => p.SetMethod == null), "Only private construction and get-only state");
Check(type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Static)
    .Select(m => m.Name).Order().SequenceEqual(["Create", "TryCreate"]), "Two public factories");
Check(!typeof(Violation).Assembly.GetReferencedAssemblies().Any(a => a.Name!.StartsWith("Immutive.", StringComparison.Ordinal)),
    "Standalone runtime");
Check(!typeof(Violation).Assembly.GetCustomAttributes<System.Runtime.CompilerServices.InternalsVisibleToAttribute>()
    .Any(friend => friend.AssemblyName.StartsWith("Immutive.StructuralView", StringComparison.Ordinal)),
    "StructuralView must use only the public contract of the independently versioned Invariants package");

int[] bounds = [int.MinValue, -1, 0, 1, 10, 20, 30, int.MaxValue];
foreach (int start in bounds)
foreach (int end in bounds)
{
    var expected = new List<string>();
    if (start >= end) expected.Add("InvalidRange:Start,End");
    if (start < 0) expected.Add("NonNegative:Start");

    Checks.Order = Checks.Sign = 0;
    if (DeliveryWindow.TryCreate(start, end, out var window, out IReadOnlyList<Violation> violations))
    {
        // Dereferencing the out value also verifies nullable flow with warnings as errors.
        Check(expected.Count == 0 && window.Start == start && window.End == end, "TryCreate success");
    }
    else Check(expected.Count > 0 && window == null, "TryCreate failure must not return a model");
    CheckViolations(violations, expected);
    Check(Checks.Order == 1 && Checks.Sign == 1, "TryCreate evaluates every rule once");

    Checks.Order = Checks.Sign = 0;
    try
    {
        var created = DeliveryWindow.Create(End: end, Start: start);
        Check(expected.Count == 0 && created.Start == start && created.End == end, "Create success");
    }
    catch (InvariantException e) when (expected.Count > 0)
    {
        CheckViolations(e.Violations, expected);
    }
    Check(Checks.Order == 1 && Checks.Sign == 1, "Create evaluates every rule once");
}

int[] points = [-1, 0, 1, 999, 1000, 1001];
foreach (int lower in points)
foreach (int upper in points)
{
    var expected = new List<string>();
    if (lower is < 0 or > 1000) expected.Add("RangeAttribute:Lower");
    if (upper is < 0 or > 1000) expected.Add("RangeAttribute:Upper");
    if (upper < lower) expected.Add("Ordered:Upper,Lower");
    bool ok = MeasurementRange.TryCreate(lower, upper, out var range, out var violations);
    Check(ok == (expected.Count == 0) && (ok ? range?.Lower == lower && range.Upper == upper : range == null),
        $"Inclusive range ({lower}, {upper})");
    CheckViolations(violations, expected);
}

var original = MeasurementRange.Create(1, 2);
var copy = original with { };
Check(!ReferenceEquals(original, copy) && original == copy, "Record copy retains valid state");
Check(!original.TryWithLower(3, out var invalid) && invalid == null &&
    original.TryWithLower(2, out var updated) && updated is { Lower: 2, Upper: 2 } &&
    original is { Lower: 1, Upper: 2 }, "Revalidate all properties on partial updates");

var ja = CultureInfo.GetCultureInfo("ja-JP");
var en = CultureInfo.GetCultureInfo("en-US");
Checks.Order = Checks.Sign = 0;
try
{
    DeliveryWindow.Create(-1, -1);
    throw new Exception("A negative, empty delivery window must fail");
}
catch (InvariantException error)
{
    var order = error.Violations[0];
    Check(order.GetMessage(ja) == "終了は開始より後に指定してください。" &&
        order.GetMessage(en) == "End must follow {start}." &&
        order.GetMessage(ja) == "終了は開始より後に指定してください。" &&
        error.Violations[1].GetMessage(ja) == "NonNegative",
        "A multi-member rule ignores member keys, keeps braces literal and falls back to the code if missing");
    CheckViolations(error.Violations, ["InvalidRange:Start,End", "NonNegative:Start"]);
    Check(Checks.Order == 1 && Checks.Sign == 1, "Displaying a failure never runs the rules again");
}

Check(!MeasurementRange.TryCreate(-1, 1001, out _, out var limits) &&
    limits[0].GetMessage(ja) == "下限は0～1000です。" &&
    limits[0].GetMessage(en) == "Minimum must be between 0 and 1000." &&
    limits[1].GetMessage(ja) == "RangeAttribute" &&
    limits[1].GetMessage(en) == "Use 0 to 1000 for Maximum.",
    "Bind member and model keys before lookup and reject malformed formats");
// Compare warm rendering of an existing violation with the same two lookups and formatting.
var resources = new System.Resources.ResourceManager(typeof(Text));
var lowerError = limits[0];
object minimum = 0, maximum = 1000;
foreach (var culture in new[] { CultureInfo.GetCultureInfo("ja"), ja, en })
{
    string Standard() => string.Format(culture,
        resources.GetString("MeasurementRange_Lower_Range", culture)!,
        resources.GetString("MeasurementRange_Lower", culture), minimum, maximum);
    string Render() => lowerError.GetMessage(culture);
    Check(Standard() == Render(), "The standard and violation paths must render identical text");
    static (double Time, long Bytes) Sample(Func<string> read)
    {
        const int count = 10000;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        int length = 0;
        for (int i = 0; i < count; i++) length += read().Length;
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start);
        if (length == 0) throw new InvalidOperationException();
        return (elapsed.TotalNanoseconds / count, (GC.GetAllocatedBytesForCurrentThread() - allocated) / count);
    }
    Sample(Standard);
    Sample(Render);
    var baseline = new (double Time, long Bytes)[7];
    var actual = new (double Time, long Bytes)[7];
    for (int i = 0; i < baseline.Length; i++)
    {
        if (i % 2 == 0) baseline[i] = Sample(Standard);
        actual[i] = Sample(Render);
        if (i % 2 != 0) baseline[i] = Sample(Standard);
    }
    Array.Sort(baseline);
    Array.Sort(actual);
    Console.WriteLine($"Localized {Environment.Version} {culture.Name} median (ns/op, B/op) standard={baseline[3]} violation={actual[3]}");
}
CheckViolations(limits, ["RangeAttribute:Lower", "RangeAttribute:Upper"]);

Check(!Limit.TryCreate(0, out _, out var outside) &&
    outside.Single().GetMessage(ja) == "範囲は1～10です。",
    "A field-specific message separates the label Limit_Range from its range constraint");

Check(!Label.TryCreate(null!, null, out _, out var issues) &&
    issues is [{ Code: "RequiredAttribute", Members: ["Name"] }, { Code: "HasAlias", Members: ["Alias"] }],
    "Skip only rules whose non-null input is missing");
Check(issues[0].GetMessage(en) == "Label name is required." &&
    issues[0].GetMessage(ja) == "名称は必須です。" &&
    issues[0].GetMessage(CultureInfo.GetCultureInfo("fr")) == "Le nom est obligatoire.",
    "Resolve the implicit required template with the same member key in all languages");
Check(issues[1].GetMessage(en) == "Enter {alias}." && issues[1].GetMessage(ja) == "別名 {alias} が必要です。",
    "A single-member rule prefers its own key across languages. Keep braces literal even in shared messages.");
Check(!Label.TryCreate("", "A", out _, out issues) && issues is [{ Code: "HasName", Members: ["Name"] }] &&
    Label.TryCreate("Box", "A", out _, out _), "Null, empty and valid inputs are distinct");
var before = CultureInfo.CurrentUICulture;
Check(!Quantity.TryCreate(0, out _, out var quantity) &&
    quantity[0].GetMessage(ja) == "個数は1～3です。" &&
    quantity[0].GetMessage(en) == "Count must be between 1 and 3." &&
    CultureInfo.CurrentUICulture.Equals(before) &&
    quantity[1].GetMessage(ja) == "単位は {個} です。",
    "Read the display getter in the requested culture. A rule code that looks like an attribute stays literal.");
Check(!@switch.Class.TryCreate(0, out _, out var plain) && plain[0].GetMessage(ja) == "RangeAttribute",
    "No resource declaration is required");
var names = @switch.@class.Create(result: 1, errors: 2, violations: 3, @default: 4);
Check(names is { result: 1, errors: 2, violations: 3, @default: 4 } &&
    !@switch.@class.TryCreate(4, 3, 2, 1, out _, out issues) &&
    issues is [{ Code: "event", Members: ["result", "default"] }],
    "Escaped identifiers and property names shared with generated locals");
Check(@switch.Class.TryCreate(1, out _, out _) && !@switch.Class.TryCreate(0, out _, out _),
    "Case-sensitive factory type names and attribute-only validation");

// A local pickup just after midnight still falls on the previous UTC day.
// 現地のうるう日の午前零時を 1 tick 過ぎた時刻は、UTC では前日。
var id = new Guid("9e8216e6-43a5-474f-9bd1-009e2b41f562");
var day = new DateOnly(2028, 2, 29);
var time = new TimeOnly(1L);
var pickup = new DateTimeOffset(day.ToDateTime(time), TimeSpan.FromMinutes(345));
var lead = TimeSpan.FromTicks(1);
var cutoff = pickup.UtcDateTime - lead;
var booking = Pickup.Create(id, day, time, pickup, lead, cutoff);
Check(booking.Id == id && booking.Day == day && booking.Time == time && booking.At.EqualsExact(pickup) &&
    booking.Lead == lead && booking.ConfirmedUtc is { Kind: DateTimeKind.Utc } confirmed && confirmed == cutoff,
    "Accept the exact cutoff and preserve ticks, local date, offset and UTC kind");
Check(Pickup.Create(id, day, time, pickup, lead, null).ConfirmedUtc == null, "Unconfirmed pickup");
Check(!Pickup.TryCreate(Guid.Empty, day.AddDays(-1), time, pickup, lead, cutoff.AddTicks(1), out var late, out issues)
    && late == null, "Reject a missing ID, inconsistent local day and confirmation one tick late");
CheckViolations(issues, ["HasId:Id", "LocalTime:Day,Time,At", "InTime:At,Lead,ConfirmedUtc"]);

const Channel both = Channel.Email | Channel.Sms;
var future = DispatchOptions.Create((Service)255, both, null);
Check(future.Kind == (Service)255 && future.Channels == both && future.Retries == null,
    "Preserve unknown service codes, combined flags and an omitted retry limit");
Check(DispatchOptions.Create(Service.Standard, null, 0) is { Channels: null, Retries: 0 } &&
    DispatchOptions.Create(Service.Express, both, 3).Retries == 3, "Both nullable range bounds are inclusive");
Check(!DispatchOptions.TryCreate(Service.Express, both, null, out _, out issues),
    "Range permits null but the express rule needs an explicit limit");
CheckViolations(issues, ["ExpressLimit:Kind,Retries"]);
foreach (int retries in new[] { -1, 4 })
{
    Check(!DispatchOptions.TryCreate(Service.Standard, (Channel)2, retries, out var options, out issues) &&
        options == null, "Reject unknown channel bits and retry limits outside the range");
    CheckViolations(issues, ["RangeAttribute:Retries", "KnownChannels:Channels"]);
}
// A valid child may still violate a sibling or parent rule. Publish only the final candidate.
var first = DeliveryWindow.Create(10, 20);
var second = DeliveryWindow.Create(20, 30);
Checks.Order = Checks.Sign = 0;
var schedule = Schedule.Create(first, second, 30);
var route = Route.Create(schedule, 10);
Check(!Route.TryCreate(schedule, 11, out var tooEarly, out issues) && tooEarly == null,
    "Grandparent rule reads a validated grandchild");
CheckViolations(issues, ["Ready:Schedule,Departure"]);
Check(!Schedule.TryCreate(first, first, 19, out var rejected, out issues) && rejected == null,
    "One rejected attempt reports both sibling and parent rules");
CheckViolations(issues, ["InSequence:First,Second", "OnTime:First,Second,Deadline"]);
Check(!Schedule.TryCreate(null!, second, -1, out _, out issues),
    "Skip only rules requiring the missing child");
CheckViolations(issues, ["RequiredAttribute:First", "RangeAttribute:Deadline"]);
Check(issues[0].GetMessage(en) == "Enter First." && issues[0].GetMessage(ja) == "Firstは必須です。",
    "The normal required-message policy also applies to children");
Check(!Schedule.TryCreate(first, null, 19, out _, out issues),
    "An optional missing child is passed to its rules");
CheckViolations(issues, ["OnTime:First,Second,Deadline"]);
Check(Checks.Order == 0 && Checks.Sign == 0, "Do not rerun rules on unchanged child snapshots");

var later = DeliveryWindow.Create(30, 40);
Check(!Schedule.TryCreate(later, second, 30, out rejected, out issues) && rejected == null,
    "Replacing the first window can break both the sequence and the deadline");
CheckViolations(issues, ["InSequence:First,Second", "OnTime:First,Second,Deadline"]);
Check(!Schedule.TryCreate(later, second, 40, out rejected, out issues) && rejected == null,
    "Extending the deadline alone cannot repair the sequence");
CheckViolations(issues, ["InSequence:First,Second"]);
Check(Schedule.TryCreate(later, null, 40, out var rescheduled, out issues) && issues.Count == 0 &&
    Route.TryCreate(rescheduled, route.Departure, out var moved, out _) &&
    moved.Schedule.First == later && moved.Schedule.Second == null &&
    route.Schedule.First == first && route.Schedule.Second == second && route.Schedule.Deadline == 30,
    "Change a child and deadline atomically, clear an optional child and reuse an unchanged departure");
Check(Checks.Order == 1 && Checks.Sign == 1, "Only creating the replacement should evaluate its own rules");
ApplicationUpdates.Check();
#if !INVARIANTS_1_0
QueryContracts.Run();
RuleContracts.Run();
PartialContracts.Run();
#endif
DiagnosticChecks.Run();
MultipleFailures.Run();
Console.WriteLine("Invariants contracts passed (64 windows, 36 ranges, updates, localized violations, nullable inputs, pickups, dispatch options)");

internal static class Checks
{
    internal static int Order, Sign;
}

[GenerateInvariantFactory(ResourceType = typeof(Text))]
public sealed partial class DeliveryWindow
{
    public int Start { get; }
    public int End { get; }

    [Invariant(nameof(Start), nameof(End), Code = "InvalidRange")]
    private static bool Ordered(int start, int end)
    {
        Checks.Order++;
        return start < end;
    }

    [Invariant(nameof(Start))]
    private static bool NonNegative(int start)
    {
        Checks.Sign++;
        return start >= 0;
    }
}

[GenerateInvariantFactory(ResourceType = typeof(Text))]
internal sealed partial record Schedule
{
    public DeliveryWindow First { get; }
    public DeliveryWindow? Second { get; }
    [Range(0, 60)] public int Deadline { get; }

    [Invariant(nameof(First), nameof(Second))]
    private static bool InSequence(DeliveryWindow first, DeliveryWindow? second) =>
        second is null || first.End <= second.Start;

    [Invariant(nameof(First), nameof(Second), nameof(Deadline))]
    private static bool OnTime(DeliveryWindow first, DeliveryWindow? second, int deadline) =>
        first.End <= deadline && (second is null || second.End <= deadline);
}

[GenerateInvariantFactory]
internal sealed partial class Route
{
    public Schedule Schedule { get; }
    public int Departure { get; }

    [Invariant(nameof(Schedule), nameof(Departure))]
    private static bool Ready(Schedule schedule, int departure) => schedule.First.Start >= departure;
}

#if INVARIANTS_1_0
[GenerateInvariantFactory(ResourceType = typeof(Text))]
#else
[GenerateInvariantFactory(ResourceType = typeof(Text), GeneratePartial = true)]
#endif
public sealed partial record MeasurementRange
{
    [Range(0, 1000)]
    public int Lower { get; }

    [Range(0, 1000)]
    public int Upper { get; }

    [Invariant(nameof(Upper), nameof(Lower))]
    private static bool Ordered(int upper, int lower) => upper >= lower;

    public bool TryWithLower(int lower, out MeasurementRange? value) =>
        TryCreate(lower, Upper, out value, out _);
}

[GenerateInvariantFactory(ResourceType = typeof(Text))]
public sealed partial class Label
{
    public string Name { get; }
    public string? Alias { get; }

    [Invariant(nameof(Name))]
    private static bool HasName(string name) => name.Length > 0;

    [Invariant(nameof(Alias))]
    private static bool HasAlias(string? alias) => alias != null;
}

[GenerateInvariantFactory]
internal sealed partial class Pickup
{
    public Guid Id { get; }
    public DateOnly Day { get; }
    public TimeOnly Time { get; }
    public DateTimeOffset At { get; }
    public TimeSpan Lead { get; }
    public DateTime? ConfirmedUtc { get; }

    [Invariant(nameof(Id))]
    private static bool HasId(Guid id) => id != Guid.Empty;

    [Invariant(nameof(Day), nameof(Time), nameof(At))]
    private static bool LocalTime(DateOnly day, TimeOnly time, DateTimeOffset at) =>
        day == DateOnly.FromDateTime(at.DateTime) && time == TimeOnly.FromDateTime(at.DateTime);

    [Invariant(nameof(At), nameof(Lead), nameof(ConfirmedUtc))]
    private static bool InTime(DateTimeOffset at, TimeSpan lead, DateTime? confirmed) =>
        lead >= TimeSpan.Zero && (confirmed == null ||
            confirmed.Value.Kind == DateTimeKind.Utc && at.UtcDateTime - confirmed.Value >= lead);
}

internal enum Service : byte { Standard = 1, Express = 2 }

[Flags]
internal enum Channel : ulong { None = 0, Email = 1, Sms = 1UL << 63 }

[GenerateInvariantFactory]
internal sealed partial record DispatchOptions
{
    public Service Kind { get; }
    public Channel? Channels { get; }
    [Range(0, 3)] public int? Retries { get; }

    [Invariant(nameof(Kind), nameof(Retries))]
    private static bool ExpressLimit(Service kind, int? retries) => kind != Service.Express || retries != null;

    [Invariant(nameof(Channels))]
    private static bool KnownChannels(Channel? channels) =>
        channels == null || (channels.Value & ~(Channel.Email | Channel.Sms)) == Channel.None;
}

[GenerateInvariantFactory(ResourceType = typeof(Text))]
internal sealed partial class Limit
{
    [Range(1, 10)] public int Range { get; }
}

[GenerateInvariantFactory(ResourceType = typeof(Text))]
internal sealed partial class Quantity
{
    [Range(1, 3), Display(Name = nameof(Text.Count), ResourceType = typeof(Text))]
    public int Value { get; }

    [Invariant(nameof(Value), Code = "RangeAttribute")]
    private static bool Positive(int value) => value > 0;
}

namespace InvariantsContracts
{
    internal sealed class Text
    {
        public static string Count => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja" ? "個数" : "Count";
    }
}

namespace @switch
{
    [GenerateInvariantFactory]
    internal sealed partial class Class
    {
        [Range(1, 2)]
        public int A { get; }
    }

    [GenerateInvariantFactory]
    internal sealed partial class @class
    {
        public int result { get; }
        public int errors { get; }
        public int violations { get; }
        public int @default { get; }

        [Invariant(nameof(result), nameof(@default))]
        private static bool @event(int left, int right) => left < right;
    }
}
