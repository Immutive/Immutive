using Immutive.StructuralView;

// アプリのリリース順に、保存した定義に加えて実際の規則と廃止済みの項目も確認する。
// Check saved definitions, actual rules and retired fields in release order.
internal static class UpdateAudit
{
    private sealed record Order(string Code, decimal Price, int Number, int Quantity);
    private sealed record CodeRule(string Id, StringComparer Comparer, bool CaseChange);
    private readonly record struct ItemId(string SchemaId, string FieldId);

    internal static void Check()
    {
        CheckComparers();
        CheckBasicType();
        CheckHistory();
    }

    private static StructureDefinitionSnapshot Save<T>(StructureSchema<T> schema)
        => StructureDefinitionSnapshot.FromJson(schema.ExportStructure(t => t.Name).ToJson());

    private static void CheckComparers()
    {
        var exact = new CodeRule("exact/v1", StringComparer.Ordinal, true);
        var folded = new CodeRule("fold/v1", StringComparer.OrdinalIgnoreCase, false);
        var input = new Order("A", 1.00m, 7, 0);
        var revised = input with { Code = "a" };

        static StructureSchema<Order> Build(CodeRule rule) => StructureSchema.From<Order>("orders",
            rules => rules.For<Order>().Member(x => x.Code).Equality(rule.Comparer, rule.Id));
        var original = Build(exact);
        var changed = Build(folded);
        if (Save(original).Compare(Save(changed)).Count != 0 ||
            !original.Compare(input, revised).HasChanges || changed.Compare(input, revised).HasChanges)
            throw new InvalidOperationException("比較器の規則と保存する契約を区別できません。");

        var code = original.GetField(x => x.Code);
        StructureSchema<Order> Register(CodeRule rule) =>
            original.WithContract(code, new(meaningId: "product"))
                .WithComparer(code, rule.Comparer, rule.Id);
        bool Matches(StructureSchema<Order> schema, CodeRule rule) =>
            schema.GetField(x => x.Code).Info.Contract is { MeaningId: "product" } contract &&
            contract.ComparisonId == rule.Id && schema.Select(code).Compare(input, revised).HasChanges == rule.CaseChange;

        var strict = Register(exact);
        var allowed = Register(folded);
        var lost = strict.WithContract(code, new(meaningId: "product"));
        var wrong = strict.WithContract(code, new(meaningId: "product", comparisonId: folded.Id));
        if (!Matches(strict, exact) || !Matches(allowed, folded) || Matches(lost, exact) || Matches(wrong, folded) ||
            Save(strict).Compare(Save(allowed)) is not [{ Before.ComparisonId: "exact/v1", After.ComparisonId: "fold/v1" }] ||
            Save(wrong).Compare(Save(allowed)).Count != 0)
            throw new InvalidOperationException("比較 ID の欠落や同じ ID の別の処理を検出できません。");

        static decimal Rounded(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
        var cents = EqualityComparer<decimal>.Create((x, y) => Rounded(x) == Rounded(y), x => Rounded(x).GetHashCode());
        var price = strict.GetField(x => x.Price);
        var amounts = strict.WithComparer(price, cents, "cents/away/v1").Select(price);
        foreach (decimal sign in new[] { 1m, -1m })
        {
            var start = input with { Price = sign };
            if (amounts.Compare(start, input with { Price = sign * 1.004m }).HasChanges ||
                !amounts.Compare(start, input with { Price = sign * 1.005m }).HasChanges)
                throw new InvalidOperationException("単価を四捨五入する境界が変わりました。");
        }
    }

    private static void CheckBasicType()
    {
        var original = StructureSchema.From<Order>("orders");
        var code = original.GetField(x => x.Code);
        var numeric = original.WithVariant<string, int>(code, value => (int.TryParse(value, out int n), n));
        var text = original.WithVariant<string, string>(code, value => (true, value));
        // 格納型を変えずに基本型を変えると、型 ID は変わらない。
        // Changing the basic type while keeping the stored type preserves the type ID.
        if (Save(numeric).Compare(Save(text)).Count != 0 ||
            numeric.GetField(x => x.Code).Info is not { ValueType: var stored, BasicType: var basic } ||
            stored != typeof(string) || basic != typeof(int) || text.GetField(x => x.Code).Info.BasicType != typeof(string))
            throw new InvalidOperationException("状態値の格納型と基本型を区別できません。");
        var before = numeric.WithContract(code, new(meaningId: "code/numeric"));
        var after = text.WithContract(code, new(meaningId: "code/text"));
        if (Save(before).Compare(Save(after)) is not [{ Before.MeaningId: "code/numeric", After.MeaningId: "code/text" }])
            throw new InvalidOperationException("基本型の変更を意味 ID で検出できません。");
    }

    private static void CheckHistory()
    {
        static StructureSchema<Order> Build(string id, Func<Order, int> read)
        {
            var schema = StructureSchema.Define<Order>("orders", b =>
            {
                b.Scalar("Code", x => x.Code);
                b.Scalar(id, read);
            });
            return schema.WithFieldId(schema.GetField<int>(id), "N");
        }

        var first = Build("Number", x => x.Number);
        var middle = StructureSchema.Define<Order>("orders", b => b.Scalar("Code", x => x.Code));
        var last = Build("Quantity", x => x.Quantity);
        var input = new Order("A", 10m, 7, 0);
        var saved = first.Select(first.GetField<int>("Number")).SaveSelection();
        try
        {
            middle.RestoreSelection(saved);
            throw new InvalidOperationException("廃止した項目を復元しました。");
        }
        catch (StructureSelectionRestoreException) { }
        if (Save(first).Compare(Save(last)).Count != 0 ||
            first.RestoreSelection(saved).Read(input).Values.Single().Value is not 7 ||
            last.RestoreSelection(saved).Read(input).Values.Single().Value is not 0)
            throw new InvalidOperationException("中間の版が必要な項目の再利用を再現できません。");

        var retired = new HashSet<ItemId>();
        var key = new ItemId("orders", "N");
        // 実際のアプリは採用済みの各版の廃止記録を保管し、移行の許可は更新ごとに指定する。
        // Keep retirement records for each adopted release and approve migrations one upgrade at a time.
        foreach (var removed in Save(first).Compare(Save(middle)).Where(d => d.Kind == StructureDefinitionChangeKind.Removed))
            retired.Add(new(removed.SchemaId, removed.FieldId));
        var updates = Save(middle).Compare(Save(last));
        if (!Reused(updates, retired, []).SequenceEqual([key]) || Reused(updates, retired, [key]).Any())
            throw new InvalidOperationException("廃止した ID と移行を承認した ID を区別できません。");

        var inventory = StructureSchema.Define<Order>("inventory", b => b.Scalar("Stock", x => x.Quantity));
        var other = middle.Extend(inventory.WithFieldId(inventory.GetField<int>("Stock"), "N"), x => x, out _);
        if (Reused(Save(middle).Compare(Save(other)), retired, []).Any())
            throw new InvalidOperationException("別のスキーマの同名 ID を再利用と判定しました。");

        var estimate = ShippingEstimate.StructureSchema.WithFieldId(ShippingEstimate.StructureFields.Delivery.Fee, "fee");
        var invoice = ShippingInvoice.StructureSchema.WithFieldId(ShippingInvoice.StructureFields.Charges.ShippingFee, "fee");
        var move = Save(estimate).Compare(Save(invoice)).Single(d => d.FieldId == "fee");
        if (move.Kind != StructureDefinitionChangeKind.Modified ||
            Reused([move], [new("shipping", "fee")], []).Any())
            throw new InvalidOperationException("同じ固定 ID の親の移動を再利用と判定しました。");
    }

    private static IEnumerable<ItemId> Reused(IEnumerable<StructureDefinitionDifference> changes,
        HashSet<ItemId> retired, HashSet<ItemId> approved) =>
        changes.Where(d => d.Kind == StructureDefinitionChangeKind.Added)
            .Select(d => new ItemId(d.SchemaId, d.FieldId))
            .Where(key => retired.Contains(key) && !approved.Contains(key));
}
