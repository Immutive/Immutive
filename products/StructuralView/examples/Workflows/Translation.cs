using System.Globalization;
using Immutive.StructuralView;

namespace Workflows;

internal static class EstimateLabels
{
    public const string Freight = nameof(Freight);
}

[GenerateStructureSchema("estimate")]
[StructureDisplayResource(typeof(EstimateLabels))]
internal sealed record Estimate(int Net, [property: StructureDisplayResourceKey(EstimateLabels.Freight)] int Shipping);

internal static class Translation
{
    private static readonly StructureResourceKey Heading = new(typeof(EstimateLabels), "Offer_Lines");

    public static string Run(int input)
    {
        var french = CultureInfo.GetCultureInfo("fr");
        var schema = Estimate.StructureSchema;

        // Check the French file before fallback can hide an omission. Include the custom table heading.
        // 既定言語で補われる前に、表の見出しも含めてフランス語のファイルを検査する。
        var resources = schema.GetMissingTranslations(french, Heading);
        var labels = MissingLabels(Draft, french).ToArray();
        if (resources is not [{ Key: EstimateLabels.Freight }] || labels is not ["RenderLabels.Modified"])
        {
            var keys = resources.Select(r => $"{r.ResourceType.Name}.{r.Key}").Concat(labels);
            throw new InvalidOperationException($"Review missing French translations ({string.Join(", ", keys)}).");
        }
        var missing = resources[0];
        var original = StructureResourceKey.GetString(missing.ResourceType, missing.Key, CultureInfo.InvariantCulture);

        // Compare the draft with the default output for the same two estimates.
        // 同じ見積もりの改訂前後を使って、翻訳案と既定の表示を照合する。
        var comparison = schema.Compare(new(100, 0), new(100 + input, input));
        var style = new StructureStyle { UICulture = french, Culture = french };
        var status = comparison.ForDisplay(style).After.Values.First().Status;
        var draft = comparison.ForDisplay(style with { Labels = Draft });
        if (original != "Shipping" || !draft.After.Values.Select(n => n.Name).SequenceEqual(["Montant", original]) ||
            status != "Modified" || draft.After.Values.Any(n => n.Status != status))
            throw new InvalidOperationException("Check which English terms reached the French report.");

        // Preview the corrections locally. The shared resource file still needs the approved translation.
        // 校正案だけに修正を適用する。確定後に共有リソースの訳も更新する。
        const string shipping = "Livraison";
        var corrected = Draft with { Modified = "Modifié" };
        var proof = (style with { Labels = corrected })
            .WithMember(Estimate.StructureFields.Shipping, new() { Label = _ => shipping });
        string preview = comparison.RenderMarkdown(proof);
        if (MissingLabels(corrected, french).Any() || !preview.Contains("| Lignes |") ||
            !preview.Contains($"| {shipping} | 0 | {input.ToString(french)} | {corrected.Modified} |"))
            throw new InvalidOperationException("Check the corrected shipping row.");
        return $"fr · {missing.ResourceType.Name}.{missing.Key} ({original} → {shipping})" +
            $" · {labels[0]} ({status} → {corrected.Modified})\n{preview}";
    }

    // Leave Modified untranslated in this draft. The first column comes from the estimate resources.
    // この翻訳案では Modified が未訳。先頭の列見出しは見積書のリソースから取得する。
    private static readonly StructureLabels Draft = new()
    {
        ResourceResolver = (key, ui) => key == "RenderLabels.Item" ? Heading.GetString(ui) : null,
        Key = "Référence", Root = "Devis", Value = "Valeur", Before = "Avant", After = "Après",
        Change = "État", Added = "Ajouté", Removed = "Supprimé", Reordered = "Ordre modifié",
        Unchanged = "Inchangé", DisplayCollision = "même valeur affichée", InlineSeparator = "→",
        Group = "Groupe", EmptyGroup = "Groupe vide", Null = "Non renseigné",
        EmptyString = "Chaîne vide", Missing = "Absent", Hidden = "Masqué", NotProjected = "Hors sélection",
        Collapsed = "détails réduits", NoChanges = "Aucune modification.", NoVisibleRows = "Aucune ligne visible.",
        HiddenChangesFormat = "Modifications masquées ({0})",
        CollapsedEventsFormat = "Modifications réduites ({0})",
        PartiallyVisibleChangesFormat = "Modifications partiellement visibles ({0})",
        UnrepresentedChangesFormat = "Modifications sans ligne associée ({0})",
        PathTransitionFormat = "{0} ({1}) → {2} ({3})", OtherPathFormat = "{0} ({1})"
    };

    private static IEnumerable<string> MissingLabels(StructureLabels labels, CultureInfo ui)
    {
        // Audit even the states and notes absent from these two estimates.
        // 今回の見積もりには現れない状態や注記も校正対象に含める。
        (string Name, string? Text)[] terms =
        [
            (nameof(labels.Item), labels.Item), (nameof(labels.Key), labels.Key),
            (nameof(labels.Root), labels.Root), (nameof(labels.Value), labels.Value),
            (nameof(labels.Before), labels.Before), (nameof(labels.After), labels.After),
            (nameof(labels.Change), labels.Change), (nameof(labels.Added), labels.Added),
            (nameof(labels.Removed), labels.Removed), (nameof(labels.Modified), labels.Modified),
            (nameof(labels.Reordered), labels.Reordered), (nameof(labels.Unchanged), labels.Unchanged),
            (nameof(labels.DisplayCollision), labels.DisplayCollision), (nameof(labels.InlineSeparator), labels.InlineSeparator),
            (nameof(labels.Group), labels.Group), (nameof(labels.EmptyGroup), labels.EmptyGroup),
            (nameof(labels.Null), labels.Null), (nameof(labels.EmptyString), labels.EmptyString),
            (nameof(labels.Missing), labels.Missing), (nameof(labels.Hidden), labels.Hidden),
            (nameof(labels.NotProjected), labels.NotProjected), (nameof(labels.Collapsed), labels.Collapsed),
            (nameof(labels.NoChanges), labels.NoChanges), (nameof(labels.NoVisibleRows), labels.NoVisibleRows),
            (nameof(labels.HiddenChangesFormat), labels.HiddenChangesFormat),
            (nameof(labels.CollapsedEventsFormat), labels.CollapsedEventsFormat),
            (nameof(labels.PartiallyVisibleChangesFormat), labels.PartiallyVisibleChangesFormat),
            (nameof(labels.UnrepresentedChangesFormat), labels.UnrepresentedChangesFormat),
            (nameof(labels.PathTransitionFormat), labels.PathTransitionFormat),
            (nameof(labels.OtherPathFormat), labels.OtherPathFormat)
        ];
        foreach (var (name, text) in terms)
        {
            string key = "RenderLabels." + name;
            if (string.IsNullOrWhiteSpace(text ?? labels.ResourceResolver?.Invoke(key, ui))) yield return key;
        }
    }
}
