internal static partial class Invoice
{
    public static (decimal Screen, bool Desk) Quote(Order lines, decimal discount, decimal rate, decimal limit)
    {
        var subtotal = Pricing.Total(lines);
        var net = Net(subtotal, discount);
        var tax = Tax(percent: rate, net: net);
        var total = Total(net, tax);
        var check = Escalate(total, limit);
        return (total, check);
    }
}
