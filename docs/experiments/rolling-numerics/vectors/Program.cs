using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using DenseVector = MathNet.Numerics.LinearAlgebra.Double.DenseVector;
using MatrixOps = Accord.Math.Matrix;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
static double[] Parse(string row) => row.Split(' ').Select(bits =>
    BitConverter.UInt64BitsToDouble(Convert.ToUInt64(bits, 16))).ToArray();

static double Dot(double[] a, double[] b)
{
    int step = Vector<double>.Count, i = 0;
    double sum = 0;
    for (; i <= a.Length - step; i += step)
        sum += Vector.Dot(new Vector<double>(a, i), new Vector<double>(b, i));
    for (; i < a.Length; i++) sum += a[i] * b[i];
    return sum;
}

static double Hypot(double[] a)
{
    double norm = 0;
    foreach (double x in a) norm = double.Hypot(norm, x);
    return norm;
}

// A single Neumaier correction, plus the product residual for dot products.
// This deliberately tests the limits of fixed binary64 state.
static double Reduce(double[] a, double[]? b = null)
{
    var sum = new Compensated();
    for (int i = 0; i < a.Length; i++)
    {
        if (b is null) sum.Add(a[i]);
        else
        {
            double product = a[i] * b[i];
            sum.Add(product);
            if (double.IsFinite(product)) sum.Add(Math.FusedMultiplyAdd(a[i], b[i], -product));
        }
    }
    return sum.Value;
}

static double Length(double[] a)
{
    double scale = 0;
    foreach (double x in a)
    {
        if (double.IsNaN(x)) return double.NaN;
        scale = Math.Max(scale, Math.Abs(x));
    }
    if (scale == 0 || double.IsInfinity(scale)) return scale;
    var squares = new Compensated();
    foreach (double x in a)
    {
        double v = x / scale;
        squares.Add(v * v);
    }
    return scale * Math.Sqrt(squares.Value);
}

using var results = File.CreateText("actual.csv");
results.WriteLine("case,arm,op,bits");
using var timing = File.CreateText("timing.csv");
timing.WriteLine("length,round,arm,op,calls,ns_per_call,bytes_per_call");
Console.WriteLine($"Runtime {Environment.Version}, Vector<double>.Count {Vector<double>.Count}");
foreach (var line in File.ReadLines("inputs.tsv"))
{
    var fields = line.Split('\t');
    var name = fields[0];
    var a = Parse(fields[1]);
    var b = Parse(fields[2]);
    if (a.Length != b.Length) throw new InvalidDataException();
    var x = new DenseVector(a);
    var y = new DenseVector(b);
    (string arm, string op, Func<double> run)[] tests =
    [
        ("bcl", "sum", () => a.Sum()),
        ("bcl", "dot", () => Dot(a, b)),
        ("bcl", "norm", () => Hypot(a)),
        ("math", "sum", () => x.Sum()),
        ("math", "dot", () => x.DotProduct(y)),
        ("math", "norm", () => x.L2Norm()),
        ("accord", "sum", () => MatrixOps.Sum(a)),
        ("accord", "dot", () => MatrixOps.Dot(a, b)),
        ("accord", "norm", () => Accord.Math.Norm.Euclidean(a)),
        ("compensated", "sum", () => Reduce(a)),
        ("compensated", "dot", () => Reduce(a, b)),
        ("compensated", "norm", () => Length(a)),
#if !INITIAL
        ("exact", "sum", () => Exact.Reduce(a)),
        ("exact", "dot", () => Exact.Reduce(a, b)),
        ("exact", "norm", () => Exact.Reduce(a, a, true)),
#if BINS
        ("bins", "sum", () => VectorBins.Sum(a)),
        ("bins", "dot", () => VectorBins.Dot(a, b)),
        ("bins", "norm", () => VectorBins.Norm(a))
#endif
#endif
    ];
    foreach (var test in tests)
        results.WriteLine($"{name},{test.arm},{test.op},{BitConverter.DoubleToUInt64Bits(test.run()):x16}");

    if (!name.StartsWith("random", StringComparison.Ordinal)) continue;
#if INITIAL
    int calls = 262144 / a.Length;
    const int rotate = 3;
#else
    int calls = 65536 / a.Length;
    const int rotate = 4;
#endif
    double result = 0;
    foreach (var test in tests)
        for (int j = 0; j < 16; j++) result += test.run();
    for (int round = 0; round < 4; round++)
    for (int i = 0; i < tests.Length; i++)
    {
        var (arm, op, run) = tests[(i + rotate * round) % tests.Length];
        long startBytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int j = 0; j < calls; j++) result += run();
        long elapsed = Stopwatch.GetTimestamp() - start;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;
        timing.WriteLine($"{a.Length},{round+1},{arm},{op},{calls},{elapsed*1e9/Stopwatch.Frequency/calls:F3},{(double)bytes/calls:F3}");
    }
    GC.KeepAlive(result);
}

struct Compensated
{
    double sum;
    double correction;

    public void Add(double x)
    {
        double s = sum + x;
        if (double.IsFinite(s))
            correction += Math.Abs(sum) >= Math.Abs(x) ? (sum - s) + x : (x - s) + sum;
        else
            correction = 0;
        sum = s;
    }
    public readonly double Value => sum + correction;
}
