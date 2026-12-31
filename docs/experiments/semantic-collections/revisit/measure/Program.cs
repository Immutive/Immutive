using System.Diagnostics;
using System.Globalization;
using Immutive.Axes;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const int count = 65536;
const int queries = 64;
const double step = 1.0 / 60;
if (args is ["--record"])
{
    // Archive a small trace of real completion times. No simulated timing noise.
    long t = Stopwatch.GetTimestamp();
    for (int i = 0; i < 1024; i++)
    {
        Thread.SpinWait(i % 29 == 0 ? 2000 : 50);
        Console.WriteLine(Stopwatch.GetElapsedTime(t).TotalSeconds.ToString("R"));
    }
    return;
}

double[] log = File.ReadAllLines(args[0]).Select(double.Parse).ToArray();
var events = SampledAxis.Copy(log, allowDuplicates: true);
var fitted = UniformAxis.Create(log[0], (log[^1] - log[0]) / (log.Length - 1), log.Length);
int wrong = 0;
for (int i = 1; i < log.Length; i++)
{
    int expected = Array.FindIndex(log, t => t >= log[i]);
    if (events.LowerBound(log[i]) != expected) throw new InvalidOperationException();
    if (fitted.LowerBound(log[i]) != expected) wrong++;
}
Console.Error.WriteLine($"Recorded {log.Length}, incorrect reconstructions {wrong} of {log.Length - 1}");
if (wrong == 0) throw new InvalidOperationException();

double[] frames = Enumerable.Range(0, count).Select(i => Math.FusedMultiplyAdd(step, i, 0)).ToArray();
Console.WriteLine("runtime,source,edits,method,trial,ns,allocated,checksum");
foreach (bool recorded in new[] { true, false })
foreach (bool edit in new[] { false, true })
{
    var input = recorded ? log : frames;
    var index = input.Length / 2;
    double midpoint = input[index - 1] + (input[index] - input[index - 1]) / 2;
    double[] keys = Enumerable.Range(0, queries).Select(i => input[(i * 509) % input.Length]).ToArray();
    keys[0] = midpoint;
    double[] expected = (double[])input.Clone();
    if (edit) expected[index] = midpoint;
    long checksum = keys.Sum(k => (long)expected.Count(x => x < k));
    for (int trial = -4; trial < 20; trial++)
    for (int j = 0; j < 2; j++)
    {
        bool hand = ((trial + j) & 1) == 0;
        int times = recorded ? 50 : 10;
        long actual = 0;
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        for (int n = 0; n < times; n++)
            actual += hand ? Direct() : Library();
        var ns = Stopwatch.GetElapsedTime(started).TotalNanoseconds / times;
        bytes = (GC.GetAllocatedBytesForCurrentThread() - bytes) / times;
        if (actual != checksum * times) throw new InvalidOperationException();
        if (trial >= 0)
            Console.WriteLine($"{Environment.Version},{(recorded ? "events" : "frames")},{(edit ? 1 : 0)},{(hand ? "hand" : "axis")},{trial},{ns:F2},{bytes},{checksum}");
    }

    long Library()
    {
        OrderedAxis axis = recorded ? SampledAxis.Copy(input, allowDuplicates: true) :
            UniformAxis.Create(0, step, count);
        if (edit) axis = axis.WithValue(index, midpoint);
        long sum = 0;
        foreach (var k in keys) sum += axis.LowerBound(k);
        return sum;
    }

    long Direct()
    {
        // Dedicated formula known to be strictly increasing for this fixed timeline.
        // Fuse the correction with creation for the generated case.
        double[]? copy = null;
        if (recorded)
        {
            copy = (double[])input.Clone();
            for (int i = 0; i < copy.Length; i++)
                if (!double.IsFinite(copy[i]) || (i != 0 && copy[i] < copy[i - 1]))
                    throw new ArgumentException();
        }
        else if (edit)
        {
            copy = new double[count];
            for (int i = 0; i < count; i++) copy[i] = Math.FusedMultiplyAdd(step, i, 0);
        }
        if (edit)
        {
            if (!double.IsFinite(midpoint) || !(copy![index - 1] < midpoint && midpoint < copy[index + 1]))
                throw new ArgumentException();
            if (recorded) copy = (double[])copy.Clone();
            copy[index] = midpoint;
        }
        long sum = 0;
        foreach (var key in keys)
        {
            if (!double.IsFinite(key)) throw new ArgumentException();
            if (copy is null)
            {
                int first = (int)Math.Clamp(Math.Ceiling(key / step), 0, count);
                while (first > 0 && Math.FusedMultiplyAdd(step, first - 1, 0) >= key) first--;
                while (first < count && Math.FusedMultiplyAdd(step, first, 0) < key) first++;
                sum += first;
            }
            else
            {
                int lo = 0, hi = copy.Length;
                while (lo < hi)
                {
                    int m = lo + ((hi - lo) >> 1);
                    if (copy[m] < key) lo = m + 1;
                    else hi = m;
                }
                sum += lo;
            }
        }
        return sum;
    }
}
