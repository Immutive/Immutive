using System.Text.Json.JsonDiffPatch;
using System.Text.Json.Nodes;
using GraphQL;
using GraphQL.Execution;
using GraphQL.Types;
using Immutive.StructuralView;
using KellermanSoftware.CompareNetObjects;
using Newtonsoft.Json.Linq;

namespace Competitors.Views;

// 一件の選択や明細の増減・並べ替えでは、返す情報が異なるため時間を比べない。
internal static class ViewChecks
{
    private static readonly Invoice Before = new([new(7, 2, 20), new(11, 1, 13), new(9, 3, 10)]);
    private static readonly Invoice Added = new([new(13, 2, 25), .. Before.Lines]);
    private static readonly Invoice Removed = new([Before.Lines[0], Before.Lines[2]]);
    // ID 9 は数量と単価が変わっても金額が等しい。ID 7 は位置も金額も変わる。
    private static readonly Invoice Mixed = new([new(9, 1, 30), new(13, 2, 25), new(7, 2, 21)]);

    internal static void Run()
    {
        CheckSelection();
        CheckQuery();
        var schema = ViewCases.Amounts;

        static bool Insert(StructureChange change, int index) => change is
            { Kind: StructureChangeKind.Added, Path: [_, { Key: 13 }], After.Children: [{ Value: 50 }] }
            && change.AfterIndex == index;
        static bool Remove(StructureChange change) => change is
            { Kind: StructureChangeKind.Removed, Path: [_, { Key: 11 }], BeforeIndex: 1, Before.Children: [{ Value: 13 }] };
        var changes = schema.Compare(Before, Mixed).Changes.ToArray();
        if (!Insert(schema.Compare(Before, Added).Changes.Single(), 0) ||
            !Remove(schema.Compare(Before, Removed).Changes.Single()) ||
            changes.Length != 4 || !changes.Any(c => Insert(c, 1)) || !changes.Any(Remove) ||
            !changes.Any(c => c is { Kind: StructureChangeKind.Modified, Path: [_, { Key: 7 }, { MemberId: "Total" }],
                Before.Value: 40, After.Value: 42 }) ||
            !changes.Any(c => c is { Kind: StructureChangeKind.Reordered,
                BeforeOrder: [7, 9], AfterOrder: [9, 7] }))
            throw new InvalidOperationException("追加、削除、金額変更、残存キー順が一致しません。");
        Bench.Feature("view-membership", ViewCases.Baseline, "追加・削除・金額・残存キー順");

        CheckPatches(Added, """{"13":[50]}""");
        CheckPatches(Removed, """{"11":[13,0,0]}""");
        CheckPatches(Mixed, """{"7":[40,42],"11":[13,0,0],"13":[50]}""");
        foreach (string method in new[] { KeyedAmounts.Newtonsoft, KeyedAmounts.SystemJson })
            Bench.Feature("view-membership", method, "追加・削除・金額とパッチ適用");
    }

    internal static void CheckMembership(Func<Invoice, InvoiceTotals> map, CompareLogic matcher)
    {
        var left = map(Before);
        static bool Insert(Difference change) => change is
            { PropertyName: "Lines[Id:13]", Object1: null, Object2: LineTotal(13, 50) };
        static bool Remove(Difference change) => change is
            { PropertyName: "Lines[Id:11]", Object1: LineTotal(11, 13), Object2: null };

        foreach (var invoice in new[] { Added, Removed })
        {
            var changes = matcher.Compare(left, map(invoice)).Differences;
            string count = invoice.Lines.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (changes.Count != 4 || !(invoice == Added ? changes.Any(Insert) : changes.Any(Remove)) ||
                !new[] { "Lines", "Lines.Length", "Lines.LongLength" }.All(name =>
                    changes.Any(c => c.PropertyName == name && c.Object1Value == "3" && c.Object2Value == count)))
                throw new InvalidOperationException("CompareNETObjects の増減と件数の通知が一致しません。");
        }

        var mixed = matcher.Compare(left, map(Mixed)).Differences;
        if (mixed.Count != 3 || !mixed.Any(Insert) || !mixed.Any(Remove) ||
            !mixed.Any(c => c is { PropertyName: "Lines[Id:7].Total", Object1: 40, Object2: 42 }))
            throw new InvalidOperationException("CompareNETObjects の明細変更が一致しません。");
        Bench.Feature("view-membership", KeyedAmounts.CompareNet, "追加・削除・金額、長さが変わると件数も通知");
    }

    private static void CheckPatches(Invoice revised, string expected)
    {
        var a = KeyedAmounts.NewtonsoftTotals(Before);
        var b = KeyedAmounts.NewtonsoftTotals(revised);
        var patch = new JsonDiffPatchDotNet.JsonDiffPatch();
        var delta = patch.Diff(a, b);
        if (!JToken.DeepEquals(delta, JToken.Parse(expected)) || !JToken.DeepEquals(patch.Patch(a.DeepClone(), delta), b))
            throw new InvalidOperationException(KeyedAmounts.Newtonsoft);

        var left = KeyedAmounts.SystemTotals(Before);
        var right = KeyedAmounts.SystemTotals(revised);
        var diff = left.Diff(right);
        if (!JsonNode.DeepEquals(diff, JsonNode.Parse(expected)) || !JsonNode.DeepEquals(left.PatchNew(diff), right))
            throw new InvalidOperationException(KeyedAmounts.SystemJson);
    }

    private static void CheckSelection()
    {
        StructureField<InvoiceLine, int> total = null!;
        StructureRepeat<Invoice, InvoiceLine> lines = null!;
        var line = StructureSchema.Define<InvoiceLine>("line", b =>
        {
            total = b.Scalar("Total", x => x.Quantity * x.UnitPrice);
            b.Scalar<int>("Cost", _ => throw new InvalidOperationException("選択外の原価を取得しました。"));
        });
        var schema = StructureSchema.Define<Invoice>("invoice", b =>
            lines = b.Repeat(nameof(Invoice.Lines), x => x.Lines, x => x.Id, line));
        var saved = schema.Select(lines.ByKey(7).Get(total)).SaveSelection();
        var selected = schema.RestoreSelection(saved);
        if (selected.Compare(Before, Mixed).Changes.Single() is not
            { Kind: StructureChangeKind.Modified, Path: [_, { Key: 7 }, { MemberId: "Total" }],
                Before.Value: 40, After.Value: 42 })
            throw new InvalidOperationException("選択した ID の金額だけを比較できません。");
        Bench.Feature("view-selection", ViewCases.Baseline, "ID 7 の金額を復元して比較、40 → 42");
    }

    private sealed class LineType : ObjectGraphType<InvoiceLine>
    {
        public LineType()
        {
            Name = "InvoiceLine";
            Field<IntGraphType, int>("id").Resolve(c => c.Source.Id);
            Field<IntGraphType, int>("total").Resolve(c => c.Source.Quantity * c.Source.UnitPrice);
            Field<IntGraphType, int>("cost").Resolve(_ => throw new InvalidOperationException("選択外の原価を取得しました。"));
        }
    }

    private static void CheckQuery()
    {
        var root = new ObjectGraphType<Invoice> { Name = "Query" };
        root.Field<LineType, InvoiceLine>("line")
            .Argument<NonNullGraphType<IntGraphType>>("id")
            .Resolve(c => c.Source.Lines.Single(x => x.Id == c.GetArgument<int>("id")));
        using var schema = new Schema { Query = root };
        schema.Initialize();
        if (schema.AllTypes["InvoiceLine"] is not LineType line || !line.HasField("total") || !line.HasField("cost"))
            throw new InvalidOperationException("GraphQL の定義が不足しています。");
        var executor = new DocumentExecuter();
        int Read(Invoice invoice)
        {
            var result = executor.ExecuteAsync(options =>
            {
                options.Schema = schema;
                options.Root = invoice;
                options.Query = "{ line(id: 7) { id total } }";
            }).GetAwaiter().GetResult();
            if (result.Errors?.Count > 0 || result.Data is not ExecutionNode node ||
                node.ToValue() is not IDictionary<string, object?> data ||
                data["line"] is not IDictionary<string, object?> item || item.Count != 2 ||
                item["id"] is not 7 || item["total"] is not int total)
                throw new InvalidOperationException("GraphQL の取得に失敗しました。", result.Errors?.FirstOrDefault());
            return total;
        }
        if (Read(Before) != 40 || Read(Mixed) != 42) throw new InvalidOperationException("GraphQL");
        Bench.Feature("view-selection", "GraphQL", "ID 7 の金額を両側で取得、40 → 42");
    }
}
