using Immutive.Purity;

internal readonly record struct Order(int Yen, int DaysLate, bool Paid);

[Observe]
internal static class Orders
{
    [Pure] public static bool Large(Order x) => x.Yen >= 10_000;
    [Pure] public static bool Late(Order x) => x.DaysLate > 0 && !x.Paid;
    [Pure] public static bool Either(Order x) => Large(x) || Late(x);
    [Pure] public static bool One(Order x) => Large(x) != Late(x);
    [Pure] public static bool Both(Order x) => Large(x) && Late(x);
    [Pure] public static bool Clear(Order x) => !Either(x);
    [Pure] public static bool VeryLarge(Order x) => x.Yen >= 50_000;
    [Pure] public static bool Duplicate(Order x) => 9_999 < x.Yen;
    [Pure] public static bool Impossible(Order x) => x.Yen < 10_000 && VeryLarge(x);
    [Pure] public static bool Always(Order x) => !Impossible(x);
}

internal readonly record struct Reading(int Celsius, int Bar, bool Offline);

[Observe]
internal static class Plant
{
    [Pure] public static bool Hot(Reading x) => !x.Offline && x.Celsius > 79;
    [Pure] public static bool Pressure(Reading x) => !x.Offline && x.Bar >= 12;
    [Pure] public static bool Alarm(Reading x) => Hot(x) || Pressure(x);
    [Pure] public static bool Stop(Reading x) => Hot(x) && Pressure(x);
    [Pure] public static bool Unavailable(Reading x) => x.Offline;
    [Pure] public static bool Normal(Reading x) => !x.Offline && !Alarm(x);
}

// Extreme endpoints and shared helpers. The two fields outside the conditions need no cuts.
internal readonly record struct Edge(int Value, bool Flag, bool Unused, int Other);
[Observe]
internal static class Limits
{
    [Pure] public static bool Bottom(Edge x) => x.Value == int.MinValue;
    [Pure] public static bool Top(Edge x) => x.Value >= int.MaxValue;
    [Pure] public static bool Outside(Edge x) => Bottom(x) || Top(x);
    [Pure] public static bool Middle(Edge x) => !Outside(x);
    [Pure] public static bool Test(Edge x) => (Outside(x) && x.Flag) || (Middle(x) && !x.Flag);
}
