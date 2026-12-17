using Immutive.StructuralView;

// A と B の双方から同じ宣言に戻る。上書きのない孫の先でも宣言の違いが残る。
// A and B return to the same declaration. Its differences remain visible beyond unmodified grandchildren.
internal static class ContractMatrix
{
    private sealed record Item(string Code, Item? A, Item? B);
    private static readonly string[] Paths = ["", "A", "B", "AA", "AB", "BA", "BB"];
    private const int Default = 1 << 7;

    internal static void Check()
    {
        var fields = new Dictionary<string, int>(StringComparer.Ordinal);
        var snapshots = Enumerable.Range(0, Default * 2).Select(Save).ToArray();
        for (int before = 0; before < snapshots.Length; before++)
        for (int after = 0; after < snapshots.Length; after++)
        {
            int expected = before ^ after;
            // 宣言の組が同じ経路は最初の一つで代表される。
            // 少なくとも一方で上書きした配置と、共有する宣言の違いを別々に数える。
            // Use the first path for each pair of declarations.
            // Count local overrides on either side separately from changes in the shared declaration.
            int local = Overrides(before) | Overrides(after);
            int found = 0;
            var changes = snapshots[before].Compare(snapshots[after]);
            foreach (var change in changes)
            {
                int bit = fields[change.FieldId];
                if (change.Kind != StructureDefinitionChangeKind.Modified || (expected & bit) == 0 ||
                    change.Before?.ComparisonId != Rule(before, bit) ||
                    change.After?.ComparisonId != Rule(after, bit))
                    throw new InvalidOperationException($"比較規則 {before} → {after} の対象または向きが違います。{change.FieldId}");
                found |= (bit & local) != 0 ? bit : Default;
            }
            if (found != (expected & (local | Default)) || (expected < Default && changes.Count != int.PopCount(expected)))
                throw new InvalidOperationException($"比較規則 {before} → {after} で変更の集合が違います。期待 {expected}、実際 {found}");
        }

        StructureDefinitionSnapshot Save(int mask)
        {
            StructureDeclaration<Item> root = null!;
            root = new("root", b =>
            {
                b.Scalar("Code", x => x.Code, comparer: Comparer(mask, Default),
                    contract: new(comparisonId: Rule(mask, Default)));
                b.GroupReference("A", x => x.A!, root);
                b.GroupReference("B", x => x.B!, root);
            });
            var schema = root.Schema;
            for (int i = 0; i < Paths.Length; i++)
            {
                int bit = 1 << i;
                var field = schema.GetField<string>(Paths[i].Select(c => c.ToString()).Append("Code").ToArray());
                if (mask == 0)
                {
                    fields.Add(field.Info.Id, bit);
                    // 上書きは孫まで。ひ孫では必ず共有する宣言に戻る。
                    // Overrides stop at grandchildren. Great-grandchildren use the shared declaration again.
                    if (Paths[i].Length == 2)
                        foreach (string child in new[] { "A", "B" })
                            fields.Add(schema.GetField<string>(Paths[i][0].ToString(), Paths[i][1].ToString(),
                                child, "Code").Info.Id, Default);
                }
                if (Rule(mask, bit) != Rule(mask, Default))
                    schema = schema.WithComparer(field, Comparer(mask, bit), Rule(mask, bit));
            }
            return StructureDefinitionSnapshot.FromJson(schema.ExportStructure(t => t.Name).ToJson());
        }
    }

    private static int Overrides(int mask) => ((mask & Default) == 0 ? mask : ~mask) & (Default - 1);
    private static StringComparer Comparer(int mask, int bit)
        => (mask & bit) == 0 ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static string Rule(int mask, int bit) => (mask & bit) == 0 ? "fold" : "exact";
}
