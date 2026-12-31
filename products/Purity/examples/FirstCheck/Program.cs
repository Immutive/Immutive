using System;
using Immutive.Purity;

Console.WriteLine(Fees.Total(200, DayOfWeek.Monday));

static class Fees
{
    [Pure]
    public static int Total(int cents, DayOfWeek day) =>
        cents + (day == DayOfWeek.Sunday ? 0 : 50);
}
