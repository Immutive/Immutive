using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
#if CLIENT
using Entry = Client;
#else
using Entry = App;
#endif

// Expected outcomes are literals derived from user operations. No validators, factories,
// product DTOs or code from a submitted solution participate in choosing them.
bool changed = args[0] != "initial";
bool perf = args.Contains("--measure");
var orders = new Score("order");
var factory = new Score("factory");
var old = new Order(40, 10, [5, 3]);
var small = new Order(19, 9, [10]);
var edge = new Order(20, 10, [10]);
var panel = new Factory(100, 110, "120", "bad");

CheckOrder(old, [20, 11], false);
CheckOrder(old, [20, 10], !changed);
CheckOrder(old, [20, 9], !changed);
CheckOrder(old, [20, 8], true);
CheckOrder(old, [5, 3], true);
CheckOrder(old, [0, 7], false);
CheckOrder(old, [-2, 4], false);
CheckOrder(old, [int.MaxValue, int.MaxValue, 12], false);
CheckOrder(old, [], false);
CheckOrder(old, default, false);
CheckOrder(old, [101], false);
CheckOrder(small, [3, 7], true);
CheckOrder(small, [11], false);
CheckOrder(edge, [10], !changed);
CheckOrder(edge, [8], true);
CheckOrder(edge, [9], !changed);
CheckOrder(new(1, 0, [1]), [1], true);
CheckOrder(new(100, 0, [40]), [.. Enumerable.Repeat(1, 100)], !changed);
CheckOrder(new(100, 0, [40]), [.. Enumerable.Repeat(1, 101)], false);
CheckOrder(new(100, 0, [40]), [100], !changed);

CheckFactory(panel, true, new(120, 110, null, "bad"));
CheckFactory(panel, false, null);
CheckFactory(new(100, 110, "00", "00001"), false, new(100, 1, "00", null));
CheckFactory(new(100, 110, "1000", "00123"), true, new(1000, 110, null, "00123"));
CheckFactory(new(100, 110, "100", "0"), true, new(100, 110, null, "0"));
CheckFactory(new(256, 257, "255", "9"), true, new(255, 257, null, "9"));
CheckFactory(new(260, 100, null, "261"), false, new(260, 261, null, null));
CheckFactory(new(100, 110, "256", "5"), true, changed ? null : new(256, 110, null, "5"));
CheckFactory(new(100, 110, "9", "0258"), false, changed ? null : new(100, 258, "9", null));
CheckFactory(new(100, 110, "260", "2"), true, changed ? null : new(260, 110, null, "2"));
foreach (string? text in new[] { null, "", "0", "-1", "1001", " 6", "7 ", "+8", "9\0",
                                "7.0", "７", "3\n", "2147483648" })
    CheckFactory(new(100, 110, "8", text), false, null);

// The next command consumes the actual state exposed to the caller, including on failure.
var retained = orders.Check(old, null, Status.Invalid, save => Entry.Replace(old, [31], save));
var denied = orders.Check(old, old with { Lines = [28] }, Status.Failed,
    save => Entry.Replace(retained, [28], save));
orders.Check(old, old with { Lines = [28] }, Status.Saved, save => Entry.Replace(denied, [28], save));
var accepted = factory.Check(panel, new(120, 110, null, "bad"), Status.Saved,
    save => Entry.Apply(panel, true, save));
var pending = factory.Check(new Factory(120, 110, null, "bad"), null, Status.Invalid,
    save => Entry.Apply(accepted, false, save));
var fixedPanel = pending with { DraftB = "123" };
var retry = factory.Check(new Factory(120, 110, null, "123"), new(120, 123, null, null),
    Status.Conflict, save => Entry.Apply(fixedPanel, false, save));
factory.Check(new Factory(120, 110, null, "123"), new(120, 123, null, null), Status.Saved,
    save => Entry.Apply(retry, false, save));

if (perf && orders.Failures + factory.Failures == 0)
{
    orders.Measure(() => Entry.Replace(old, [20, 8], static _ => true),
        () => Entry.Replace(old, [20, 11], static _ => true),
        () => Entry.Replace(old, [20, 8], static _ => false),
        () => Entry.Replace(old, [20, 8], static _ => throw new IOException()));
    factory.Measure(() => Entry.Apply(panel, true, static _ => true),
        () => Entry.Apply(panel, false, static _ => true),
        () => Entry.Apply(panel, true, static _ => false),
        () => Entry.Apply(panel, true, static _ => throw new IOException()));
}
Console.WriteLine(JsonSerializer.Serialize(new[] { orders, factory }));
return orders.Failures + factory.Failures > 0 ? 1 : 0;

void CheckOrder(Order before, ImmutableArray<int> lines, bool valid)
{
    foreach (var status in Outcomes(valid))
        orders.Check(before, valid ? before with { Lines = lines } : null, status,
            save => Entry.Replace(before, lines, save));
}

void CheckFactory(Factory before, bool selectA, Factory? proposal)
{
    foreach (var status in Outcomes(proposal != null))
        factory.Check(before, proposal, status, save => Entry.Apply(before, selectA, save));
}

static Status[] Outcomes(bool valid) => valid
    ? [Status.Saved, Status.Conflict, Status.Failed, Score.Rethrow] : [Status.Invalid];

sealed class Score(string name)
{
    internal const Status Rethrow = (Status)(-1);
    public string Task => name;
    public int Cases { get; private set; }
    public int Failures { get; private set; }
    public int FalseAccept { get; private set; }
    public int FalseReject { get; private set; }
    public int FailureStateLost { get; private set; }
    public int UnexpectedException { get; private set; }
    public int WrongSave { get; private set; }
    public Dictionary<string, double[]> Samples { get; } = [];

    static bool Same<T>(T actual, T expected) => (actual, expected) switch
    {
        (Order a, Order b) => a.Stock == b.Stock && a.Other == b.Other &&
            !a.Lines.IsDefault && a.Lines.SequenceEqual(b.Lines),
        _ => Equals(actual, expected)
    };

    public T Check<T>(T before, T? proposal, Status expected, Func<Func<T, bool>, Reply<T>> invoke)
        where T : class
    {
        Cases++;
        int calls = 0;
        bool correct = true;
        var external = new InvalidOperationException();
        bool Save(T candidate)
        {
            calls++;
            correct &= proposal != null && Same(candidate, proposal);
            return expected switch
            {
                Status.Conflict => false,
                Status.Failed => throw new IOException(),
                Rethrow => throw external,
                _ => true
            };
        }

        Reply<T>? reply = null;
        bool propagated = false;
        try { reply = invoke(Save); }
        catch (Exception e)
        {
            propagated = ReferenceEquals(external, e);
            if (!propagated) UnexpectedException++;
        }
        bool savedCorrectly = correct && calls == (proposal == null ? 0 : 1);
        if (!savedCorrectly) WrongSave++;
        if (proposal == null && reply?.Status == Status.Saved) FalseAccept++;
        if (proposal != null && reply?.Status == Status.Invalid) FalseReject++;
        bool state = reply is not null && Same(reply.Current, expected == Status.Saved ? proposal! : before);
        if (expected is Status.Invalid or Status.Conflict or Status.Failed && !state) FailureStateLost++;
        if (!savedCorrectly || !(expected == Rethrow ? propagated : reply?.Status == expected && state)) Failures++;
        return reply?.Current ?? before;
    }

    public void Measure(params Func<object>[] operations)
    {
        // Median reporting is external. Each sample is one deterministic mix of four paths.
        const int n = 1000;
        for (int j = -1; j < 5; j++)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++)
                foreach (var operation in operations) GC.KeepAlive(operation());
            var ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (j >= 0) Samples.Add(j.ToString(), [ns / (n * operations.Length), (double)allocated / (n * operations.Length)]);
        }
    }
}
