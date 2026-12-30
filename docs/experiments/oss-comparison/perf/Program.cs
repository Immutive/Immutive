using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Umbraco.Cms.Core.Configuration.Models.Validation;
using Settings = Umbraco.Cms.Core.Configuration.Models.ScheduledPublishingSettings;

IValidateOptions<Settings> validator = new ScheduledPublishingSettingsValidator();
const long s = TimeSpan.TicksPerSecond;
(long Ticks, bool Align, string Expected)[] cases =
[
    (60*s, true, "ok"), (0, true, "positive"), (1, false, "ok"), (7*s, true, "clock"),
    (3600*s, true, "ok"), (-1, false, "positive"), (7*s, false, "ok"), (s+1, true, "clock"),
    (long.MinValue, true, "positive"), (-1, true, "positive"), (0, false, "positive"),
    (1, true, "clock"), (s/2, true, "clock"), (s, true, "ok"), (12*s, true, "ok"),
    (3601*s, true, "clock"), (long.MaxValue, true, "clock"), (long.MaxValue, false, "ok")
];
Settings[] inputs = cases.Select(c => new Settings
    { Period = TimeSpan.FromTicks(c.Ticks), AlignToClock = c.Align }).ToArray();

if (args is ["check"])
{
    int errors = 0;
    for (int i = 0; i < cases.Length; i++)
    foreach (string? name in new[] { null, "", "pilot" })
    {
        var (ticks, align, expected) = cases[i];
        var input = inputs[i];
        string? prior = null;
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            string[] messages = [];
            string? exception = null;
            string actual;
            try
            {
                var result = validator.Validate(name, input);
                messages = result.Failures?.ToArray() ?? [];
                actual = result.Succeeded ? "ok" : result.Failed ? "reject" : "skip";
                if (actual == "reject" && messages.Length == 1 && messages[0] == result.FailureMessage)
                    actual = Classify(messages[0]);
            }
            catch (Exception e)
            {
                actual = "exception";
                exception = e.GetType().FullName;
            }
            bool changed = input.Period.Ticks != ticks || input.AlignToClock != align;
            bool falseAccept = actual == "ok" && expected != "ok";
            bool falseReject = actual != "ok" && actual != "exception" && actual != "skip" && expected == "ok";
            string record = JsonSerializer.Serialize(new { actual, messages, exception });
            bool unstable = prior != null && record != prior;
            prior = record;
            bool pass = !changed && !unstable && actual == expected && messages.Length == (expected == "ok" ? 0 : 1);
            if (!pass) errors++;
            Console.WriteLine(JsonSerializer.Serialize(new { ticks, align, name, attempt, expected, actual,
                messages, exception, changed, falseAccept, falseReject, unstable, pass }));
        }
    }
    return errors == 0 ? 0 : 1;
}
if (args is not ["measure"]) throw new ArgumentException("check | measure");

_ = Stopwatch.GetTimestamp();
_ = GC.GetAllocatedBytesForCurrentThread();
long heap = GC.GetTotalMemory(true);
long allocated = GC.GetAllocatedBytesForCurrentThread();
long start = Stopwatch.GetTimestamp();
bool first = validator.Validate(null, inputs[0]).Succeeded;
long coldTicks = Stopwatch.GetTimestamp() - start;
long coldBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
long coldHeap = GC.GetTotalMemory(true) - heap;

const int n = 400_000;
int warm = Batch(40_000);
heap = GC.GetTotalMemory(true);
allocated = GC.GetAllocatedBytesForCurrentThread();
start = Stopwatch.GetTimestamp();
int accepted = Batch(n);
long elapsed = Stopwatch.GetTimestamp() - start;
long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
long live = GC.GetTotalMemory(true) - heap;
GC.KeepAlive(inputs);
GC.KeepAlive(validator);
if (!first || warm != 20_000 || accepted != n / 2) throw new InvalidOperationException();
Console.WriteLine(JsonSerializer.Serialize(new { hz = Stopwatch.Frequency, coldTicks, coldBytes, coldHeap,
    n, accepted, elapsed, bytes, live }));
return 0;

int Batch(int count)
{
    int accepted = 0;
    for (int i = 0; i < count; i++)
        if (validator.Validate(null, inputs[i & 7]).Succeeded) accepted++;
    return accepted;
}

static string Classify(string message)
{
    const string key = "Configuration entry Umbraco:CMS:ScheduledPublishing:Period ";
    if (message == key + "must be greater than zero.") return "positive";
    const string rule = key + "must be a whole number of seconds that divides evenly into one hour (3600 seconds) "
        + "when Umbraco:CMS:ScheduledPublishing:AlignToClock is enabled";
    if (!message.StartsWith(rule, StringComparison.Ordinal)) return "unknown";
    var examples = Regex.Matches(message[rule.Length..], @"-?\d+(?:\.\d+)?");
    return examples.Count > 0 && examples.All(m => int.TryParse(m.Value, out var v) && v > 0 && 3600 % v == 0)
        ? "clock" : "examples";
}
