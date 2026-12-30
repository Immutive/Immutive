using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Immutive.RollingStatistics;

Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}");
switch (args)
{
    case ["stack"]:
        Probe(2);
        Probe(65_536);
        break;
    case ["bounds"]:
        CheckSubtraction();
        break;
    default:
        throw new ArgumentException("Expected stack or bounds");
}

[MethodImpl(MethodImplOptions.NoInlining)]
static void Probe(int capacity)
{
    var doubles = new DoubleWindow(capacity);
    var integers = new Int32Window(capacity);
    double[] finite = [double.Epsilon, -double.MaxValue, 1.0, double.BitIncrement(1.0), -1.0, 1e-210, 1e305];
    WindowStatistics x = default, y = default;
    for (int k = 0; k < capacity + 64; ++k)
    {
        x = doubles.Push(finite[k % finite.Length]);
        y = integers.Push((k & 1) == 0 ? int.MinValue : int.MaxValue);
    }
    Console.WriteLine($"Capacity {capacity}, double {x.Count} {x.Mean:R} {x.SampleVariance:R}, int {y.Count} {y.Mean:R} {y.SampleVariance:R}");
    if (capacity == 2)
    {
        // An odd 54-bit square gives a tie with an even retained significand.
        integers.Push(0);
        Console.WriteLine($"Integer tie {integers.Push(104_857_601).SampleVariance:R}");
    }
}

static void CheckSubtraction()
{
    var method = typeof(DoubleWindow).GetMethod("SubtractSquare", BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new MissingMethodException(nameof(DoubleWindow), "SubtractSquare");
    var subtract = method.CreateDelegate<Subtract>();
    var random = new Random(546);
    int checks = 0;
    BigInteger b = BigInteger.One << 64;
    for (int n = 1; n <= 34; ++n)
    {
        BigInteger limit = BigInteger.One << (64 * n);
        BigInteger min = limit >> 64;
        List<BigInteger> values = [
            limit - 1, limit - 2, limit - 3, min, min + 1, 2 * min - 1,
            limit >> 1, (limit >> 1) - 1, limit - min - 1, limit - min, 3 * min - 1,
            limit - (limit - 1) / (b - 1)
        ];
        for (int i = 0; i < 48; ++i)
        {
            byte[] data = new byte[8 * n];
            random.NextBytes(data);
            values.Add(new BigInteger(data, isUnsigned: true) | min);
        }
        foreach (var s in values)
        {
            var square = s * s;
            BigInteger[] sources = [
                square, square + 1, square + b - 1, square + (b - 1) * min,
                limit * limit - 1, limit * limit, BigInteger.One << (int)square.GetBitLength()
            ];
            foreach (var source in sources)
            {
                if (source < square) throw new InvalidOperationException("Invalid probe input");
                var magnitude = Limbs(s);
                var digits = Limbs(source);
                const ulong guard = 0xDEADBEEFCAFEBABE;
                var buffer = new ulong[digits.Length + 2];
                buffer[0] = buffer[^1] = guard;
                digits.CopyTo(buffer, 1);
                var result = buffer.AsSpan(1, digits.Length);
                subtract(result, magnitude);
                if (Read(result) != source - square || Read(magnitude) != s ||
                    buffer[0] != guard || buffer[^1] != guard)
                    throw new InvalidOperationException($"Mismatch at n={n}, s={s}, source={source}");
                ++checks;
            }
        }
    }
    Console.WriteLine($"SubtractSquare OK {checks} checks");
}

static BigInteger Read(ReadOnlySpan<ulong> values) =>
    new(MemoryMarshal.AsBytes(values), isUnsigned: true);

static ulong[] Limbs(BigInteger value)
{
    var limbs = new ulong[(value.GetBitLength() + 63) / 64];
    if (!value.TryWriteBytes(MemoryMarshal.AsBytes(limbs.AsSpan()), out _, isUnsigned: true))
        throw new InvalidOperationException("Cannot encode probe input");
    return limbs;
}

delegate void Subtract(Span<ulong> result, ReadOnlySpan<ulong> s);
