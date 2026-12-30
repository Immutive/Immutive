using Immutive.RollingStatistics;
using Xunit;

public class OrderTests
{
    [Fact]
    public void SeparateStreamsCanReachTheSameWindowInDifferentOrders()
    {
        // Only the final multiset is equivalent. Intermediate windows need
        // not agree, and no window instance is shared between workers.
        double[] input = [Math.ScaleB(1, 510), 1, double.Epsilon, -Math.ScaleB(1, 510),
            1e-200, -1, -double.Epsilon, 0.1, 0.2, 0.2, -2, -3, 1, -0d, 0d, 2, 5];
        int[] counts = [int.MaxValue, int.MinValue, 0, 1, -1, 2, 2, 3, -5, 5, 8, -13, 21, -34, 55, 0, 0];
        var expected = Exact.Evaluate(input);
        var integerExpected = Exact.Evaluate(Array.ConvertAll(counts, x => (double)x));
        foreach (int degree in new[] { 1, 2 })
        {
            Parallel.For(0, input.Length * 2, new ParallelOptions { MaxDegreeOfParallelism = degree }, offset =>
            {
                var a = new DoubleWindow(input.Length);
                var b = new Int32Window(counts.Length);
                for (int j = 0; j < offset; j++)
                {
                    a.Push(j % 2 == 0 ? double.NaN : double.MaxValue);
                    b.Push(int.MinValue);
                }
                WindowStatistics x = default, y = default;
                for (int j = 0; j < input.Length; j++)
                {
                    int i = (j + offset) % input.Length;
                    if (offset >= input.Length) i = input.Length - 1 - i;
                    x = a.Push(input[i]);
                    y = b.Push(counts[i]);
                }
                Assert.Equal(expected, x);
                Assert.Equal(integerExpected, y);
            });
        }
    }
}
