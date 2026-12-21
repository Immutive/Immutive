using System.Globalization;
using Immutive.StructuralView;

// Compile beside the documented app, separately from the downloadable Program.cs.
// 配布する Program.cs の実行後に同じプロジェクトで検証する。
static class SchemaSampleChecks
{
    public static void Verify(StructureSchema<App>[] sources, StructureSchema<App> typed, App before, App after)
    {
        var definition = sources[0].ExportStructure(t => t.FullName!);
        var moved = after with { Nodes = [after.Nodes[1], after.Nodes[0]] };
        var empty = after with { Nodes = [] };
        var missing = after with { Nodes = [after.Nodes[1]] };
        foreach (var schema in sources)
        {
            Require(definition.Compare(schema.ExportStructure(t => t.FullName!)).Count == 0, "schema");
            // English is the neutral resource. GetMissingTranslations never falls back to it.
            // 英語は既定のリソース。翻訳検査は親言語や既定言語で補わない。
            Require(schema.GetMissingTranslations(CultureInfo.InvariantCulture).Count == 0, "Labels.resx");
            Require(schema.GetMissingTranslations(CultureInfo.GetCultureInfo("ja")).Count == 0, "Labels.ja.resx");
            Require(schema.GetMissingTranslations(CultureInfo.GetCultureInfo("en")).Count == 6, "resource keys");

            var read = schema.Read(after).Values.Select(x => (x.Path.ToString(), x.Value));
            Require(read.SequenceEqual(new (string, object?)[]
            {
                ("$.Limits.Timeout", 60), ("$.Name", "prod"), ("$.Nodes[web].Id", "web"),
                ("$.Nodes[web].Port", 443), ("$.Nodes[db].Id", "db"), ("$.Nodes[db].Port", 5432)
            }), "paths and values");

            var changes = schema.Compare(before, after).Changes
                .Select(x => (x.Path.ToString(), x.Kind, x.Before!.Value, x.After!.Value));
            Require(changes.SequenceEqual(new (string, StructureChangeKind, object?, object?)[]
            {
                ("$.Limits.Timeout", StructureChangeKind.Modified, 30, 60),
                ("$.Nodes[web].Port", StructureChangeKind.Modified, 80, 443)
            }), "two changes");
            Require(schema.Compare(after, moved).Changes.Single().Kind == StructureChangeKind.Reordered, "key");
            Require(schema.Compare(after, missing).Changes.Single().Kind == StructureChangeKind.Removed, "removed");
            Require(schema.Compare(after, empty).Changes.Count(x => x.Kind == StructureChangeKind.Removed) == 2, "empty");

            var nodes = schema.GetRepeat<Node>(nameof(App.Nodes));
            var field = nodes.Element.GetField<int>(nameof(Node.Port));
            var selected = schema.Select(nodes.ByKey("web").Get(field));
            Require(selected.SaveSelection() == typed.SaveSelection(), "typed selection");
            var positional = StructureSchema.Define<App>("app", b =>
                b.Repeat(nameof(App.Nodes), x => x.Nodes, nodes.Element));
            var first = positional.GetRepeat<Node>(nameof(App.Nodes)).ByIndex(0).Get(field);
            Require(positional.Select(first).Read(moved).Values.Single().Value is 5432, "index");
            Reject(() => nodes.ByIndex(0));
            Reject(() => positional.RestoreSelection(selected.SaveSelection()));
            Reject(() => nodes.Element.GetField<int>("Porrt"));
            foreach (var target in sources)
            {
                var restored = target.RestoreSelection(selected.SaveSelection());
                Require(restored.Read(moved).Values.Single().Value is 443, "web follows the key");
                foreach (var input in new[] { empty, missing })
                    Require(restored.Read(input).Values.Single().Status == StructureValueStatus.Missing, "missing");
            }
        }
    }

    static void Reject(Action attempt)
    {
        try { attempt(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Accepted an invalid selector.");
    }

    static void Require(bool ok, string check)
    {
        if (!ok) throw new InvalidOperationException("SchemaSources failed on " + check);
    }
}
