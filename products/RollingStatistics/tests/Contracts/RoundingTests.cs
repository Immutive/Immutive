using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Immutive.RollingStatistics;
using Xunit;
using Xunit.Abstractions;

public class RoundingTests(ITestOutputHelper output)
{
    [Fact]
    public void LargeIntegerVarianceIsRoundedOnlyAfterDivision()
    {
        var w = new Int32Window(3);
        w.Push(1_049_212_531);
        w.Push(-1_506_121_583);
        var result = w.Push(-1_590_866_245);
        // Converting n*Q - S*S to double before dividing by six gives
        // the next higher representable number for this triple.
        Assert.Equal(2.2511550058992195e18, result.SampleVariance);
    }

    [Fact]
    public void HalfwayValuesAndTheirNeighbours()
    {
        // Adjacent values alternate the direction of ties-to-even. The
        // middle block spans the largest subnormal and smallest normal.
        foreach (double lo in new[] { 0, double.Epsilon,
            Math.BitDecrement(Math.ScaleB(1d, -1022)), 1, Math.BitIncrement(1),
            Math.BitDecrement(2), Math.BitDecrement(double.MaxValue) })
        {
            double hi = Math.BitIncrement(lo);
            double expected = (BitConverter.DoubleToInt64Bits(lo) & 1) == 0 ? lo : hi;
            foreach (int sign in new[] { -1, 1 })
            {
                var w = new DoubleWindow(2);
                w.Push(sign * lo);
                Assert.Equal(sign * expected, w.Push(sign * hi).Mean);
                Assert.Equal(sign * hi, w.Push(sign * hi).Mean);
            }
        }

        // For [0,x] the sample variance is x²/2. At x=2^-537 the
        // answer is exactly halfway between zero and the first subnormal.
        double halfway = Math.ScaleB(1d, -537);
        foreach (var x in new[] { Math.BitDecrement(halfway), halfway, Math.BitIncrement(halfway) })
        {
            var w = new DoubleWindow(2);
            w.Push(0);
            Assert.Equal(x > halfway ? double.Epsilon : 0, w.Push(x).SampleVariance);
        }
    }

    [Fact]
    public void ExactReferenceAndRepeatableOutput()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int updates = 0;

        void Compare(WindowStatistics expected, WindowStatistics actual)
        {
            Assert.Equal(expected, actual);
            writer.Write(actual.Count);
            // NaN payloads and zero signs are outside the output contract.
            foreach (var x in new[] { actual.Mean, actual.SampleVariance, actual.Minimum, actual.Maximum })
                writer.Write(double.IsNaN(x) ? 0xfff8000000000000UL : BitConverter.DoubleToUInt64Bits(x == 0 ? 0 : x));
            updates++;
        }

        void Check(int width, double[] samples, bool integers = false)
        {
            var w = new DoubleWindow(width);
            var ints = integers ? new Int32Window(width) : null;
            for (int i = 0; i < samples.Length; ++i)
            {
                var expected = Exact.Evaluate(samples.AsSpan(Math.Max(0, i + 1 - width), Math.Min(width, i + 1)));
                Compare(expected, w.Push(samples[i]));
                Assert.Equal(w.Count, expected.Count);
                if (ints != null) Compare(expected, ints.Push((int)samples[i]));
            }
        }

        double max = double.MaxValue, tiny = double.Epsilon;
        double boundary = Math.ScaleB(Math.Sqrt(2), 512);
        Check(2, [0, Math.BitDecrement(boundary), 0, boundary, 0, Math.BitIncrement(boundary),
            0, max, max, -max, -max, -tiny, 0, tiny, 2*tiny, 3*tiny]);
        // A distant low bit must break the tie even if the leading words match.
        double next = Math.BitIncrement(1);
        foreach (double residual in new[] { -tiny, 0, tiny })
            Check(4, [2, 2 * next, 0, residual, -2, -2 * next, 0, residual]);
        Check(3, [double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity,
            double.NaN, 0, 1, 2, double.NaN, double.NaN, 0, 1, 2, 3]);
        Check(4, [max, tiny, -max, -tiny, -0d, -max, max, 0]);

        // Exactly specified bit streams, including special values.
        ulong seed = 546;
        ulong Next()
        {
            seed ^= seed << 13;
            seed ^= seed >> 7;
            return seed ^= seed << 17;
        }
        foreach (int width in new[] { 2, 3, 15, 16, 17, 31, 32, 33, 129 })
        {
            Check(width, Enumerable.Range(0, 384).Select(_ => BitConverter.UInt64BitsToDouble(Next())).ToArray());
            Check(width, Enumerable.Range(0, 384).Select(_ => (double)unchecked((int)Next())).ToArray(), true);
            Check(width, Enumerable.Range(0, 384).Select(_ =>
                BitConverter.UInt64BitsToDouble((Next() & ((1UL << 52) - 1)) | (1045UL << 52))).ToArray());
        }

        foreach (int width in new[] { 511, 512, 513, 4096, 65535, 65536 })
        {
            // Test full-width carries and eviction without rescanning each prefix.
            var w = new DoubleWindow(width);
            var ticks = new Int32Window(width);
            double[] high = new double[width], integers = new double[width];
            for (int i = 0; i < width; i++)
            {
                w.Push(high[i] = max);
                ticks.Push((int)(integers[i] = int.MinValue));
            }
            high[0] = -max;
            integers[0] = int.MaxValue;
            Compare(Exact.Evaluate(high), w.Push(-max));
            Compare(Exact.Evaluate(integers), ticks.Push(int.MaxValue));
            for (int i = 1; i < width; i++) w.Push(0.2);
            Compare(new(width, 0.2, 0, 0.2, 0.2), w.Push(0.2));
        }

        string digest = Convert.ToHexString(SHA256.HashData(stream.ToArray()));
        output.WriteLine($"RollingStatistics {RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture} updates={updates} SHA256={digest}");
        Assert.Equal(13903, updates);
        Assert.Equal("125F46911902D7EABEB7AA44F5E7ED525F38B12EE574493CC92AF3DDF3F0B5F7", digest);
    }
}
