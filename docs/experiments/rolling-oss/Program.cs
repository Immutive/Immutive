using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using Energy.App.Standalone.Extensions;
using Energy.App.Standalone.Features.Analysis.Services.Analysis;
using Energy.App.Standalone.Features.Analysis.Services.Analysis.AnalysisModels;
using Energy.App.Standalone.Features.Analysis.Services.Analysis.Interfaces;
using Energy.App.Standalone.Features.Setup.Meter.Store.StateObjects;
using Energy.Shared;

internal static partial class Program
{
    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    // Independent fixed-point oracle for these nonnegative inputs. The unit,
    // exact conversion and precision preconditions are checked on every value.
    private static BigInteger Units(double value)
    {
        var scaled = Math.ScaleB(value, 80);
        Require(value >= 0 && double.IsFinite(value) && double.IsInteger(scaled), "not on grid");
        return new BigInteger(scaled);
    }

    private static double RoundedMean(BigInteger sum, int count)
    {
        if (sum.IsZero) return 0;
        int shift = checked((int)(sum / count).GetBitLength() - 53);
        Require(shift >= 0, "input out of oracle range");
        BigInteger denominator = (BigInteger)count << shift;
        var q = BigInteger.DivRem(sum, denominator, out var r);
        if (2 * r > denominator || (2 * r == denominator && !q.IsEven)) ++q;
        return Math.ScaleB((double)q, shift - 80);
    }

    private static long Distance(double x, double expected)
    {
        Require(double.IsFinite(x) && x >= 0, "unexpected result");
        return Math.Abs(BitConverter.DoubleToInt64Bits(x) - BitConverter.DoubleToInt64Bits(expected));
    }

    private readonly record struct Message(int Bytes, int Values, TimeSpan Delay);
    private readonly record struct Snapshot(long Sent, long Bytes, double Latency, double Values);
    private delegate double Replay(int cadence, Action<Snapshot> inspect);
    private static readonly Replay[] Replays = [Current, Integer, Real, Both, Manual];
    private static readonly Message[] Events = Enumerable.Range(0, 40_000).Select(i =>
    {
        int count = i % 13 == 0 || i is >= 250 and < 401 ? 0 : 1 + i * 37 % 128;
        long ticks = i < 100 ? 10_500 : 1 + i * 17971L % 3_000_001;
        return new Message(32 + count * 12, count, TimeSpan.FromTicks(ticks));
    }).ToArray();

    private static Snapshot[] Expected()
    {
        // Use differences of exact prefix sums, indexed independently by
        // all sends (latency) and sends with a known count (notifications).
        var totals = new List<BigInteger> { 0 };
        var counts = new List<long> { 0 };
        var expected = new List<Snapshot> { default };
        long bytes = 0;
        foreach (var e in Events)
        {
            bytes += e.Bytes;
            totals.Add(totals[^1] + Units(e.Delay.TotalMilliseconds));
            if (e.Values > 0) counts.Add(counts[^1] + e.Values);
            int n = Math.Min(100, totals.Count - 1), k = Math.Min(100, counts.Count - 1);
            expected.Add(new(totals.Count - 1, bytes,
                RoundedMean(totals[^1] - totals[totals.Count - 1 - n], n),
                k == 0 ? 0 : (double)(counts[^1] - counts[counts.Count - 1 - k]) / k));
        }
        return expected.ToArray();
    }

    private static void CheckDiagnostics()
    {
        var expected = Expected();
        Snapshot[] baseline = null;
        Console.WriteLine("variant,field,reads,rawDiffCurrent,n1DiffCurrent,rawDiffRef,n1DiffRef,maxUlp");
        foreach (var run in Replays)
        {
            string name = run.Method.Name;
            var rows = new List<Snapshot>();
            run(1, rows.Add);
            baseline ??= rows.ToArray();
            Require(rows.Count == expected.Length, "reads");
            foreach (bool latency in new[] { true, false })
            {
                double Field(Snapshot row) => latency ? row.Latency : row.Values;
                int changed = 0, shown = 0, wrong = 0, shownWrong = 0;
                long worst = 0;
                for (int i = 0; i < rows.Count; ++i)
                {
                    Require(rows[i].Sent == expected[i].Sent && rows[i].Bytes == expected[i].Bytes, "counters");
                    double x = Field(rows[i]), y = Field(baseline[i]), z = Field(expected[i]);
                    if (x != y) ++changed;
                    if (x.ToString("N1") != y.ToString("N1")) ++shown;
                    if (x != z) ++wrong;
                    if (x.ToString("N1") != z.ToString("N1")) ++shownWrong;
                    worst = Math.Max(worst, Distance(x, z));
                    if (i == 0 || (!latency && Events[i - 1].Values == 0))
                        Require(x == (i == 0 ? 0 : Field(rows[i - 1])), "missing notification");
                    if (!latency || name is "Real" or "Both")
                        Require(z == 0 ? x == 0 : Distance(x, z) <= 1, "mean");
                    if (latency && name == "Integer") Require(x == y, "unchanged stream");
                }
                string field = latency ? "milliseconds" : "notifications";
                Console.WriteLine($"{name},{field},{rows.Count},{changed},{shown},{wrong},{shownWrong},{worst}");
            }
            int j = 0;
            run(100, row => { Require(row == rows[j], "read cadence"); j += 100; });
            Require(j == 40100, "sparse reads");
        }
    }

    private static readonly ImmutableList<TariffDetailState> Tariffs = [new()
    {
        IsHourOfDayFixed = true, DateAppliesFrom = new DateTime(2000, 1, 1),
        PencePerKWh = 25m, DailyStandingChargePence = 48m
    }];
    private static readonly Func<IForecastReadingsMovingAverage>[] Forecasts = [
        () => new ForecastReadingsMovingAverageCurrent(new CostCalculator(), new CostedReadingsToDailyAggregator()),
        () => new ForecastReadingsMovingAverageReal(new CostCalculator(), new CostedReadingsToDailyAggregator()),
        () => new ForecastReadingsMovingAverageManual(new CostCalculator(), new CostedReadingsToDailyAggregator())
    ];
    private static readonly string[] ForecastNames = ["Current", "Real", "Manual"];

    private static List<double> captured;
    [Conditional("VERIFY")]
    internal static void Capture(double value) => captured?.Add(value);

    private static ImmutableList<BasicReading> Meter() =>
        File.ReadLines("meter.tsv").Select(line =>
        {
            var fields = line.Split('\t');
            return new BasicReading
            {
                Utc = DateTime.SpecifyKind(DateTime.ParseExact(fields[0], "s", CultureInfo.InvariantCulture),
                                           DateTimeKind.Utc),
                KWh = decimal.Parse(fields[1]) / 60000m
            };
        }).ToImmutableList();

    private static ImmutableList<BasicReading> Boundary(int n)
    {
        var start = new DateTime(2024, 8, 1, 0, 0, 0, DateTimeKind.Utc);
        // Deliberate missing time after the 700th observation. The last row
        // supplies the forecast date and is outside the history slice.
        return Enumerable.Range(0, n).Select(i => new BasicReading
        {
            Utc = start.AddMinutes(30 * (i >= 700 ? i + 1 : i)), KWh = (1 + i % 271) / 1000m
        }).Append(new BasicReading { Utc = start.AddDays(150), KWh = 1m }).ToImmutableList();
    }

    private static void Short(ImmutableList<BasicReading> data, Type type)
    {
        foreach (var create in Forecasts)
        {
            Exception error = null;
            try { create().GetDailyCostedReadings(data, Tariffs); }
            catch (Exception e) { error = e; }
            Require(error?.GetType() == type, $"short input {data.Count} {error?.GetType()}");
        }
    }

    private static List<DailyCostedReading> Daily(IEnumerable<BasicReading> history, DateTime last)
    {
        // Independent projection of this constant tariff. Match by day-of-year
        // as in the consumer, including the handling of a leap year.
        var groups = history.ToLookup(x => x.Utc.DayOfYear);
        var results = new List<DailyCostedReading>();
        for (int day = -60; day <= 180; day++)
        {
            var date = last.Date.AddDays(day);
            var group = groups[date.DayOfYear];
            if (!group.Any()) continue;
            results.Add(new()
            {
                UtcTime = date, TariffAppliesFrom = Tariffs[0].DateAppliesFrom.Value,
                PencePerKWh = 25m, TariffDailyStandingChargePence = 48m, IsFixedCostPerHour = true,
                KWh = group.Sum(x => x.KWh),
                ReadingTotalCostPounds = group.Sum(x => (25m * x.KWh + 1m) / 100m)
            });
        }
        return results;
    }

    private static void CheckForecast(string label, ImmutableList<BasicReading> readings)
    {
        const int width = 1440;
        var last = readings[^1].Utc;
        var selected = readings.Where(x => x.Utc >= last.Date.AddYears(-1).AddDays(-30)
                                        && x.Utc < last.Date.AddDays(-30)).ToArray();
        var prefix = new BigInteger[selected.Length + 1];
        for (int i = 0; i < selected.Length; ++i)
            prefix[i + 1] = prefix[i] + Units((double)selected[i].KWh);
        var expected = Enumerable.Range(width, selected.Length - width)
            .Select(i => RoundedMean(prefix[i] - prefix[i - width], width)).ToArray();
        var exact = expected.Select((x, i) =>
            new BasicReading { Utc = selected[width + i].Utc, KWh = (decimal)x }).ToArray();
        var daily = Daily(exact, last);
        BasicReading[] baseline = null;
        double[] initial = null;
        ImmutableList<DailyCostedReading> upstream = null;
        for (int arm = 0; arm < Forecasts.Length; ++arm)
        {
            var service = Forecasts[arm]();
            var method = service.GetType().GetMethod("GetMovingAverageHistoricalReadings",
                                                     BindingFlags.Instance | BindingFlags.NonPublic);
            var historical = method.CreateDelegate<Func<ImmutableList<BasicReading>, IEnumerable<BasicReading>>>(service);
            captured = [];
            var series = historical(readings).ToArray();
            var means = captured.ToArray();
            captured = null;
            var days = service.GetDailyCostedReadings(readings, Tariffs);
            Require(series.Length == expected.Length && means.Length == expected.Length, "forecast count");
            Require(days.SequenceEqual(Daily(series, last)), "daily projection");
            Require(days.Select(x => x.UtcTime).SequenceEqual(daily.Select(x => x.UtcTime)), "dates");
            initial ??= means;
            baseline ??= series;
            upstream ??= days;
            int raw = 0, moved = 0, different = 0, converted = 0, inaccurate = 0;
            long worst = 0;
            for (int i = 0; i < series.Length; ++i)
            {
                Require(series[i].Utc == exact[i].Utc && series[i].KWh == (decimal)means[i], "time or decimal");
                long distance = Distance(means[i], expected[i]);
                worst = Math.Max(worst, distance);
                if (means[i] != initial[i]) ++raw;
                if (series[i].KWh != baseline[i].KWh) ++moved;
                if (distance > 0) ++different;
                if (series[i].KWh != exact[i].KWh) ++converted;
                if (expected[i] == 0 ? means[i] != 0 : distance > 1) ++inaccurate;
            }
            if (ForecastNames[arm] == "Real") Require(inaccurate == 0, "real forecast");
            int energy = 0, cost = 0, display = 0, costRef = 0, displayRef = 0;
            decimal largest = 0;
            for (int i = 0; i < days.Count; ++i)
            {
                var item = days[i];
                decimal x = item.ReadingTotalCostPounds;
                decimal y = upstream[i].ReadingTotalCostPounds;
                decimal z = daily[i].ReadingTotalCostPounds;
                if (item.KWh != upstream[i].KWh) ++energy;
                if (x != y) ++cost;
                if (x.eToMoneyFormat() != y.eToMoneyFormat()) ++display;
                if (x != z) ++costRef;
                if (x.eToMoneyFormat() != z.eToMoneyFormat()) ++displayRef;
                largest = Math.Max(largest, Math.Abs(x - y));
            }
            Console.WriteLine($"{label},{ForecastNames[arm]},{selected.Length},{series.Length},{raw},{moved}," +
                $"{different},{converted},{inaccurate},{worst},{days.Count},{energy},{cost},{display}," +
                $"{costRef},{displayRef},{largest:G29}");
        }
    }

    private static double sink;
    private static void Measure(string scenario, string[] names, Func<double>[] operations, int count)
    {
        for (int i = 0; i < 2; ++i)
            foreach (var op in operations) sink += op();
        for (int round = 0; round < 2 * names.Length; ++round)
        {
            for (int position = 0; position < names.Length; ++position)
            {
                int index = (position + round) % names.Length;
                var op = operations[index];
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int repeat = 0; repeat < count; ++repeat) sink += op();
                var elapsed = Stopwatch.GetElapsedTime(start);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Console.WriteLine($"{scenario},{round},{position},{names[index]},{count}," +
                    $"{elapsed.TotalMicroseconds / count:F3},{bytes / (double)count:F1}");
            }
        }
    }

#if VERIFY
    private static void AuditConversions(ImmutableList<BasicReading> meter)
    {
        var latest = meter[^1].Utc.Date;
        var shared = new Immutive.RollingStatistics.DoubleWindow(1440);
        using var log = File.CreateText("values.tsv");
        foreach (var item in meter)
        {
            if (item.Utc < latest.AddYears(-1).AddDays(-30) || item.Utc >= latest.AddDays(-30)) continue;
            double appValue = (double)item.KWh;
            int watts = decimal.ToInt32(decimal.Round(item.KWh * 60000m));
            double common = watts / 60000.0;
            double mean = shared.Push(common).Mean;
            log.WriteLine($"{item.KWh:G29}\t{BitConverter.DoubleToInt64Bits(appValue)}\t" +
                $"{BitConverter.DoubleToInt64Bits(common)}\t{BitConverter.DoubleToInt64Bits(mean)}\t{(decimal)mean:G29}");
        }
    }
#endif

    private static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var meter = Meter();
        Require(meter.Count == 68240, "meter");
#if VERIFY
        AuditConversions(meter);
        CheckDiagnostics();
        Short([], typeof(InvalidOperationException));
        Short(Boundary(1439), typeof(ArgumentOutOfRangeException));
        Console.WriteLine("case,variant,selected,outputs,rawDiffCurrent,decimalDiffCurrent,rawDiffRef," +
            "decimalDiffRef,overTolerance,maxUlp,days,dailyKWhDiffCurrent,costDiffCurrent," +
            "displayDiffCurrent,costDiffRef,displayDiffRef,maxCostDiffCurrent");
        foreach (int n in new[] { 1440, 1441, 4000 }) CheckForecast(n.ToString(), Boundary(n));
        CheckForecast("UCI", meter);
#else
        Console.WriteLine("scenario,round,order,variant,runs,us,bytes");
        foreach (int cadence in new[] { 1, 100 })
            Measure("diagnostics-" + cadence, Replays.Select(op => op.Method.Name).ToArray(),
                Replays.Select<Replay, Func<double>>(op => () => op(cadence, null)).ToArray(), 2);
        Measure("forecast", ForecastNames, Forecasts.Select<Func<IForecastReadingsMovingAverage>, Func<double>>(
            create => () => (double)create().GetDailyCostedReadings(meter, Tariffs)[^1].ReadingTotalCostPounds
        ).ToArray(), 4);
        Require(sink > 0, "measurement");
#endif
    }
}
