using Immutive.Purity;

// The priority count is stronger than the target, so its presence can give
// an alternative, shorter reason. The planner doesn't know any of the names.
internal readonly record struct Bill(int Yen, int DaysLate, bool Paid, bool Review);

[Observe]
internal static class Bills
{
    [Pure] public static bool Large(Bill x) => x.Yen >= 10_000;
    [Pure] public static bool Late(Bill x) => x.DaysLate > 0 && !x.Paid;
    [Pure] public static bool Flag(Bill x) => x.Review;
    [Pure] public static bool Joint(Bill x) => Large(x) && Late(x) && Flag(x);
    [Pure] public static bool Urgent(Bill x) => x.Yen >= 100_000 && Late(x) && Flag(x);
    [Pure] public static bool Small(Bill x) => x.Yen < 10_000;
    [Pure] public static bool Duplicate(Bill x) => x.Yen > 9_999;
}

internal readonly record struct Machine(int Celsius, int Bar, bool Running);

[Observe]
internal static class Machines
{
    [Pure] public static bool Hot(Machine x) => x.Celsius >= 80;
    [Pure] public static bool Pressure(Machine x) => x.Bar >= 12;
    [Pure] public static bool Online(Machine x) => x.Running;
    [Pure] public static bool Stop(Machine x) => Hot(x) && Pressure(x) && Online(x);
    [Pure] public static bool Critical(Machine x) => x.Celsius >= 100 && Pressure(x) && Online(x);
    [Pure] public static bool Cool(Machine x) => !Hot(x);
    [Pure] public static bool Offline(Machine x) => !Online(x);
    [Pure] public static bool Alarm(Machine x) => (Hot(x) || Pressure(x)) && Online(x);
}
