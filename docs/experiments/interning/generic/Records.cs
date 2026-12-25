namespace GenericProbe;

// Second schema, lossless by construction. No model-specific comparers.
// Both levels use ordinary record equality and contain only immutable values.
internal sealed record Rate(string Code, int Units, int Scale, long Bits);
internal sealed record Listing(string? Label, Rate Rate);

internal sealed class Records(Mode mode)
{
    private readonly Pair<Rate,Listing>? pair = mode == Mode.None ? null : new(mode);

    internal Listing[] Map(Row[] rows)
    {
        var result = new Listing[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            var r = rows[i];
            if (string.IsNullOrWhiteSpace(r.Code) || r.Units < 0 || r.Scale is < 0 or > 28 ||
                !double.IsFinite(BitConverter.Int64BitsToDouble(r.Bits)) || r.Label?.Length > 64)
                throw new ArgumentException("Invalid input");
            var price = new Rate(r.Code.Trim(), r.Units, r.Scale, r.Bits);
            if (pair != null) price = pair.Child(price);
            var listing = new Listing(r.Label, price);
            result[i] = pair?.Parent(listing) ?? listing;
        }
        return result;
    }
}
