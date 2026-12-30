using System;
using Accord.Statistics.Moving;
using MathNet.Numerics.Statistics;
using QuanTAlib;

public static class Peer
{
    public static Func<double, (double Mean, double Variance, double Min, double Max)> Create(string name, int width)
    {
        switch (name)
        {
            case "math":
            {
                var window = new MovingStatistics(width);
                return x =>
                {
                    window.Push(x);
                    return (window.Mean, window.Variance, window.Minimum, window.Maximum);
                };
            }
            case "accord":
            {
                var normal = new MovingNormalStatistics(width);
                var range = new MovingRangeStatistics(width);
                return x =>
                {
                    normal.Push(x);
                    range.Push(x);
                    return (normal.Mean, normal.Variance, range.Min, range.Max);
                };
            }
            case "quanta":
            {
                var mean = new Sma(width);
                var variance = new Variance(width, isPopulation: false);
                var min = new Min(width, decay: 0);
                var max = new Max(width, decay: 0);
                return x =>
                {
                    var tick = new TValue(default(DateTime), x, true, true);
                    return (mean.Calc(tick).Value, variance.Calc(tick).Value,
                            min.Calc(tick).Value, max.Calc(tick).Value);
                };
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(name));
        }
    }
}
