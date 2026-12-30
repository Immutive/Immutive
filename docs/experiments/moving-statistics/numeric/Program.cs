using System;
using System.IO;
using MathNet.Numerics.Statistics;

// Supplementary compatibility probe. One binary trace per compiled application.
using var writer = new BinaryWriter(File.Create(args[0]));
var random = new Random(507);
void Number(double x) => writer.Write(double.IsNaN(x) ? double.NaN : x);
foreach (int w in new[] {1,2,3,16,31,32,33,63,64,65,511,512,513})
{
    var stats = new MovingStatistics(w);
    for (int i = 0; i < 8192; ++i)
    {
        double x = (i % 2053) switch
        {
            10 => double.NaN,
            1009 => double.PositiveInfinity,
            1010 => double.NegativeInfinity,
            1016 => double.PositiveInfinity,
            _ => random.Next(10) switch
            {
                0 => -0d, 1 => +0d, 2 => 123.456, 3 => -1d,
                _ => (random.Next(2001)-1000) / 7d
            }
        };
        stats.Push(x);
        writer.Write(stats.Count);
        Number(stats.Minimum); Number(stats.Maximum); Number(stats.Mean);
        Number(stats.Variance); Number(stats.PopulationVariance);
        Number(stats.StandardDeviation); Number(stats.PopulationStandardDeviation);
    }
}
