using System;
using Immutive.Purity;

Console.WriteLine(Sampling.Replay(120));

static class Sampling
{
    [Pure]
    public static int Replay(int saved) =>
        Pick(true, saved, value => value, _ => Environment.TickCount);

    static T Pick<T>(bool recorded, T input, Func<T, T> stored, Func<T, T> live) =>
        recorded ? stored(input) : live(input);
}
