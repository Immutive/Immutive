// The graph provides wiring. These functions know nothing about their neighbours.
internal static partial class Invoice
{
    private static decimal Net(decimal gross, decimal discount) => gross > discount ? gross - discount : 0m;
    private static decimal Tax(decimal net, decimal percent) => net * percent / 100m;
    private static decimal Total(decimal net, decimal tax) => net + tax;
    private static bool Escalate(decimal amount, decimal limit) => amount > limit;
}
