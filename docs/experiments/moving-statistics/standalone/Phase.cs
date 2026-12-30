using System;
using System.Diagnostics;
using System.Globalization;
#if ORIGINAL
using MathNet.Numerics.Statistics;
#else
using StandaloneProbe;
#endif
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
int size=512;
var s=new MovingStatistics(size);
for(int i=0;i<8*size;i++)s.Push(i*17%521);
var start=new long[256];
var middle=new long[start.Length];
double observe=0;
for (int k=0;k<start.Length;k++)
{
    for (int i=0;i<size;i++)
    {
        double value=(k*size+i)*17%521;
        if(i==0 || i==size/2)
        {
            long t0=Stopwatch.GetTimestamp();
            s.Push(value);
            observe+=s.Mean;
            long t1=Stopwatch.GetTimestamp();
            (i==0 ? start : middle)[k]=t1-t0;
        }
        else s.Push(value);
    }
}
for(int i=0;i<start.Length;i++)
    Console.WriteLine($"{args[0]},{args[1]},{i},{start[i]*1e9/Stopwatch.Frequency:F2},{middle[i]*1e9/Stopwatch.Frequency:F2}");
Console.Error.WriteLine($"{args[0]}: {observe:R}");
