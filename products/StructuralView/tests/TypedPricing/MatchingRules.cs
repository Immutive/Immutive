using System.Collections.Immutable;
using Immutive.StructuralView;

internal static class MatchingRules
{
    private sealed record Offer(string Sku, decimal Price);
    private sealed record Feed(ImmutableArray<Offer> Items);

    public static void Check()
    {
        CheckMatching();
        CheckCombinations();
        Reject(() => StructureSchema.From<Feed>("feed", r =>
            r.For<Feed>().Member(x => x.Items).Elements<string>()), "Feed.Items", "Offer", "String");
        Reject(() => StructureSchema.From<Delivery>("delivery", r =>
            r.For<Delivery>().Member(x => x.Packages).Elements<Service>()), "Delivery.Packages", "Set");
    }

    private static void CheckMatching()
    {
        static StructureSchema<Feed> Define(StringComparer keys, StringComparer values) =>
            StructureSchema.From<Feed>("feed", rules =>
            {
                rules.For<Feed>().Member(x => x.Items).Elements<Offer>().KeyMember(x => x.Sku, keys);
                rules.For<Offer>().Member(x => x.Sku).Equality(values);
            });

        var before = new Feed([new("tea", 20m)]);
        var after = new Feed([new("TEA", 20m)]);
        var exact = StringComparer.Ordinal;
        var folded = StringComparer.OrdinalIgnoreCase;
        var replacements = Define(exact, folded).Compare(before, after).Changes.ToArray();
        var spelling = Define(folded, exact).Compare(before, after).Changes.Single();
        if (replacements.Length != 2 || !replacements.Any(c => c.Kind == StructureChangeKind.Removed) ||
            !replacements.Any(c => c.Kind == StructureChangeKind.Added) ||
            spelling.Kind != StructureChangeKind.Modified || spelling.Path.LastSegment?.MemberId != nameof(Offer.Sku) ||
            Define(folded, folded).Compare(before, after).HasChanges)
            throw new InvalidOperationException("Match the SKU first, then compare its spelling.");
    }

    [Flags]
    private enum Service { Track = 1, Cool = 2, Both = Track | Cool }
    private sealed record Delivery(IReadOnlySet<Service> Packages, Service Enabled);

    private static void CheckCombinations()
    {
        var bundle = StructureFlags.Set<Service>("bundle", out var bits);
        StructureRepeat<Delivery, Service> packages = null!, enabled = null!;
        var schema = StructureSchema.Define<Delivery>("delivery", b =>
        {
            packages = b.Set(nameof(Delivery.Packages), x => x.Packages, bundle);
            enabled = b.Flags(nameof(Delivery.Enabled), x => x.Enabled);
        });
        // The carrier sells one bundle. The customer selects two services.
        // 配送会社の商品は 1 セット。利用者が選んだサービスは 2 種類。
        var delivery = new Delivery(new HashSet<Service> { Service.Both }, Service.Both);
        var bit = bits.Element.GetField<Service>();
        var selected = schema.Select(
            packages.ByKey(Service.Both).Repeat(bits).ByKey(Service.Track).Get(bit),
            packages.ByKey(Service.Track).Repeat(bits).ByKey(Service.Track).Get(bit),
            enabled.Key(Service.Track), enabled.Key(Service.Both));
        var results = selected.Read(delivery).Values.ToArray();
        if (results is not [{ Value: Service.Track }, { Status: StructureValueStatus.Missing },
                            { Value: Service.Track }, { Status: StructureValueStatus.Missing }])
            throw new InvalidOperationException("Check the complete bundle key and the individual bit key.");
    }

    private static void Reject(Action build, params string[] details)
    {
        try { build(); }
        catch (InvalidOperationException e)
        {
            if (details.All(part => e.Message.Contains(part, StringComparison.Ordinal))) return;
            throw new InvalidOperationException("Identify the member and expected type or collection in the error.", e);
        }
        throw new InvalidOperationException("Invalid element rules must fail when defining the schema.");
    }
}
