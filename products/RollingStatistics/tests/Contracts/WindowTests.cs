using Immutive.RollingStatistics;
using Xunit;

public class WindowTests
{
    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(65537)]
    [InlineData(int.MaxValue)]
    public void InvalidCapacity(int capacity)
    {
        Assert.Throws<ArgumentOutOfRangeException>("capacity", () => new DoubleWindow(capacity));
        Assert.Throws<ArgumentOutOfRangeException>("capacity", () => new Int32Window(capacity));
    }

    [Theory]
    [InlineData((long)int.MaxValue + 1)]
    [InlineData((long)int.MinValue - 1)]
    public void FailedCheckedConversionLeavesTheWindowUntouched(long sample)
    {
        var w = new Int32Window(2);
        w.Push(1);
        w.Push(2);
        Assert.Throws<OverflowException>(() => w.Push(checked((int)sample)));
        Assert.Equal(2, w.Count);
        Assert.Equal(new WindowStatistics(2, 3, 2, 2, 4), w.Push(4));
    }

    [Fact]
    public void AnOldReadingIsUnaffectedByLaterPushes()
    {
        var values = new Int32Window(3);
        Assert.Equal(0, values.Count);
        var one = values.Push(1);
        values.Push(2);
        var full = values.Push(3);
        var next = values.Push(4);
        Assert.Equal(1, one.Count);
        Assert.True(double.IsNaN(one.SampleVariance));
        Assert.Equal((2d, 1d, 1d, 3d), (full.Mean, full.SampleVariance, full.Minimum, full.Maximum));
        Assert.Equal((3d, 1d, 2d, 4d), (next.Mean, next.SampleVariance, next.Minimum, next.Maximum));
        Assert.Equal(values.Capacity, next.Count);
    }

    [Fact]
    public void NoResidualVarianceAfterAnOutlierLeaves()
    {
        var w = new DoubleWindow(2);
        w.Push(0.1);
        w.Push(0.2);
        Assert.Equal(0, w.Push(0.2).SampleVariance);
    }

    [Fact]
    public void NonFiniteValuesExpireAtTheirOwnPositions()
    {
        var w = new DoubleWindow(3);
        w.Push(double.NaN);
        w.Push(double.PositiveInfinity);
        var a = w.Push(double.NegativeInfinity);
        Assert.True(double.IsNaN(a.Mean) && double.IsNaN(a.SampleVariance)
                    && double.IsNaN(a.Minimum) && double.IsNaN(a.Maximum));
        var b = w.Push(4);
        Assert.True(double.IsNaN(b.Mean) && double.IsNaN(b.SampleVariance));
        Assert.Equal(double.NegativeInfinity, b.Minimum);
        Assert.Equal(double.PositiveInfinity, b.Maximum);
        Assert.Equal(double.NegativeInfinity, w.Push(5).Mean);
        Assert.Equal(1, w.Push(6).SampleVariance);
        Assert.Equal(double.PositiveInfinity, w.Push(double.PositiveInfinity).Mean);
    }
}
