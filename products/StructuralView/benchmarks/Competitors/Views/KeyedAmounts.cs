using System.Globalization;
using System.Text.Json.JsonDiffPatch;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using Immutive.StructuralView;
using KellermanSoftware.CompareNetObjects;
using Mapster;
using Newtonsoft.Json.Linq;
using Org.XmlUnit.Builder;
using Org.XmlUnit.Diff;
using Changes = System.Collections.Generic.List<(int Id, int Before, int After)>;

namespace Competitors.Views;

// XmlSerializer は公開型を要求する。
public sealed class LineXml
{
    [XmlAttribute] public int Id { get; set; }
    [XmlAttribute] public int Total { get; set; }
}

internal static class KeyedAmounts
{
    internal const string CompareNet = "Mapster+CompareNETObjects";
    internal const string Newtonsoft = "Newtonsoft.Json+JsonDiffPatch.Net";
    internal const string SystemJson = "System.Text.Json+SystemTextJson.JsonDiffPatch";
    internal const string Xml = "XmlSerializer+XMLUnit";

    public static IEnumerable<(string Method, Func<Invoice, Invoice, Changes> Compare)> Cases()
    {
        yield return (ViewCases.Baseline, (left, right) =>
        {
            var changes = new Changes();
            foreach (var change in ViewCases.Amounts.Compare(left, right).Changes)
            {
                if (change.Kind == StructureChangeKind.Reordered) continue;
                if (change is not { Kind: StructureChangeKind.Modified, Before.Value: int a, After.Value: int b }
                    || change.Path[1].Key is not int id || change.Path[2].MemberId != nameof(Amount.Total))
                    throw new InvalidOperationException("金額以外の変更があります。");
                changes.Add((id, a, b));
            }
            return changes;
        });

        // 左右で明細 ID が一意で同じ集合のときだけ使える集計。
        yield return ("Dictionary", (left, right) =>
        {
            var totals = left.Lines.ToDictionary(x => x.Id, x => x.Quantity * x.UnitPrice);
            var changes = new Changes();
            foreach (var line in right.Lines)
            {
                int a = totals[line.Id], b = line.Quantity * line.UnitPrice;
                if (a != b) changes.Add((line.Id, a, b));
            }
            return changes;
        });

        var config = new TypeAdapterConfig();
        config.NewConfig<InvoiceLine, LineTotal>().Map(a => a.Total, x => x.Quantity * x.UnitPrice);
        var map = config.GetMapFunction<Invoice, InvoiceTotals>();
        yield return ("Mapster+Dictionary", (left, right) => ById(map(left), map(right)));
        yield return ("Mapperly+Dictionary", (left, right) => ById(LineMapper.Project(left), LineMapper.Project(right)));

        var matcher = new CompareLogic();
        matcher.Config.IgnoreCollectionOrder = true;
        matcher.Config.CollectionMatchingSpec.Add(typeof(LineTotal), [nameof(LineTotal.Id)]);
        matcher.Config.MaxDifferences = int.MaxValue;
        ViewChecks.CheckMembership(map, matcher);
        yield return (CompareNet, (left, right) =>
        {
            const string prefix = "Lines[Id:";
            const string suffix = "].Total";
            var changes = new Changes();
            foreach (var diff in matcher.Compare(map(left), map(right)).Differences)
            {
                var path = diff.PropertyName;
                if (!path.StartsWith(prefix, StringComparison.Ordinal) || !path.EndsWith(suffix, StringComparison.Ordinal)
                    || diff.Object1 is not int a || diff.Object2 is not int b)
                    throw new InvalidOperationException(path);
                int id = int.Parse(path.AsSpan(prefix.Length, path.Length - prefix.Length - suffix.Length),
                    CultureInfo.InvariantCulture);
                changes.Add((id, a, b));
            }
            return changes;
        });

        var patch = new JsonDiffPatchDotNet.JsonDiffPatch();
        yield return (Newtonsoft, (left, right) =>
        {
            var changes = new Changes();
            var delta = patch.Diff(NewtonsoftTotals(left), NewtonsoftTotals(right));
            if (delta is null) return changes;
            foreach (var property in ((JObject)delta).Properties())
            {
                if (property.Value is not JArray { Count: 2 } pair)
                    throw new InvalidOperationException(property.Name);
                changes.Add((int.Parse(property.Name, CultureInfo.InvariantCulture), (int)pair[0], (int)pair[1]));
            }
            return changes;
        });

        yield return (SystemJson, (left, right) =>
        {
            var changes = new Changes();
            var delta = SystemTotals(left).Diff(SystemTotals(right));
            if (delta is null) return changes;
            foreach (var (key, value) in delta.AsObject())
            {
                if (value is not JsonArray { Count: 2 } pair)
                    throw new InvalidOperationException(key);
                changes.Add((int.Parse(key, CultureInfo.InvariantCulture),
                    pair[0]!.GetValue<int>(), pair[1]!.GetValue<int>()));
            }
            return changes;
        });

        var serializer = new XmlSerializer(typeof(LineXml[]));
        XDocument Write(Invoice invoice)
        {
            var lines = invoice.Lines.Select(x => new LineXml { Id = x.Id, Total = x.Quantity * x.UnitPrice }).ToArray();
            var document = new XDocument();
            using (var writer = document.CreateWriter()) serializer.Serialize(writer, lines);
            return document;
        }
        var byId = new DefaultNodeMatcher(ElementSelectors.ByNameAndAttributes(nameof(LineXml.Id)));
        yield return (Xml, (left, right) =>
        {
            var changes = new Changes();
            var diff = DiffBuilder.Compare(Input.FromDocument(Write(left)))
                .WithTest(Input.FromDocument(Write(right))).WithNodeMatcher(byId)
                .CheckForSimilar().Build();
            foreach (var d in diff.Differences)
            {
                var c = d.Comparison;
                if (c.Type != ComparisonType.ATTR_VALUE ||
                    c.ControlDetails.Target is not XmlAttribute { Name: nameof(LineXml.Total) } a ||
                    c.TestDetails.Target is not XmlAttribute { Name: nameof(LineXml.Total) } b ||
                    a.OwnerElement?.GetAttribute("Id") is not { } id || b.OwnerElement?.GetAttribute("Id") != id)
                    throw new InvalidOperationException("XMLUnit");
                changes.Add((int.Parse(id, CultureInfo.InvariantCulture), int.Parse(a.Value, CultureInfo.InvariantCulture),
                    int.Parse(b.Value, CultureInfo.InvariantCulture)));
            }
            return changes;
        });
    }

    private static Changes ById(InvoiceTotals left, InvoiceTotals right)
    {
        var totals = left.Lines.ToDictionary(x => x.Id, x => x.Total);
        var changes = new Changes();
        foreach (var x in right.Lines)
        {
            int old = totals[x.Id];
            if (old != x.Total) changes.Add((x.Id, old, x.Total));
        }
        return changes;
    }

    internal static JObject NewtonsoftTotals(Invoice input)
    {
        var result = new JObject();
        foreach (var line in input.Lines)
            result.Add(line.Id.ToString(CultureInfo.InvariantCulture), line.Quantity * line.UnitPrice);
        return result;
    }

    internal static JsonObject SystemTotals(Invoice input)
    {
        var result = new JsonObject();
        foreach (var line in input.Lines)
            result.Add(line.Id.ToString(CultureInfo.InvariantCulture), line.Quantity * line.UnitPrice);
        return result;
    }
}
