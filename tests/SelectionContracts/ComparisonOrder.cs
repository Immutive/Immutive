using System.Runtime.CompilerServices;
using Immutive.StructuralView;

namespace CombinationTests;

[GenerateStructureSchema("price-list")]
internal sealed record PriceList(PriceLine[] Lines);
internal sealed record PriceLine(string Code, int? Price);

internal static class ComparisonOrder
{
    private enum Choice { Full, All, Key, Filter }
    private static readonly StringComparer Keys = StringComparer.OrdinalIgnoreCase;
    private static readonly StructurePath Lines = StructurePath.Root.AppendMember(nameof(PriceList.Lines));

    internal static void Check()
    {
        var item = StructureSchema.Define<PriceLine>("line", b =>
        {
            b.Scalar(nameof(PriceLine.Code), x => x.Code);
            b.Scalar(nameof(PriceLine.Price), x => x.Price);
        });
        var manual = StructureSchema.Define<PriceList>("price-list", b =>
            b.Repeat(nameof(PriceList.Lines), o => o.Lines, l => l.Code, item, Keys));
        var orders = Permute("ABC").ToArray();
        Require(orders.Length == 16);
        Run("生成", WithKey(PriceList.StructureSchema));
        Run("手書き", manual);
        Run("Reflection", WithKey(StructureSchema.From<PriceList>("price-list")));
        UseCase.Verified(42);

        static StructureSchema<PriceList> WithKey(StructureSchema<PriceList> schema)
            => schema.WithKey(schema.GetRepeat<PriceLine>(nameof(PriceList.Lines)), l => l.Code, Keys);

        void Run(string name, StructureSchema<PriceList> full)
        {
            var lines = full.GetRepeat<PriceLine>(nameof(PriceList.Lines));
            var price = lines.Element.GetField<int?>(nameof(PriceLine.Price));
            int pairs = 0, visits = 0;
            foreach (var choice in Enum.GetValues<Choice>())
            {
                var schema = choice switch
                {
                    Choice.Full => full,
                    Choice.All => full.Select(lines.All().Get(price)),
                    Choice.Key => full.Select(lines.ByKey("A").Get(price)),
                    _ => full.Select(lines.Where(price, p => p == 1).Get(price))
                };
                foreach (string left in orders)
                foreach (string right in orders)
                {
                    try
                    {
                        var before = Input(left.ToLowerInvariant(), 0);
                        var after = Input(right, 1);
                        var expected = Expected(before.Lines, after.Lines, choice).ToArray();
                        var forward = CheckComparison(schema.Compare(before, after), expected);
                        CheckComparison(schema.CompareTrees(schema.Read(before), schema.Read(after)), expected);
                        var backward = CheckComparison(schema.Compare(after, before),
                            Expected(after.Lines, before.Lines, choice).ToArray());
                        Require(forward.Length == backward.Length);
                        foreach (var change in forward)
                        {
                            var inverse = backward.Single(c => c.Path.Equals(change.Path));
                            Require(inverse.Path.GetHashCode() == change.Path.GetHashCode());
                            Require(SameSource(change.Before, inverse.After) && SameSource(change.After, inverse.Before));
                        }

                        // 途中で停止する全位置と、停止せず完了する場合を照合する。
                        // Check every possible stopping point and a traversal that runs to completion.
                        for (int stop = 1; stop <= expected.Length + 1; stop++)
                        {
                            var visitor = new Visitor(expected, stop);
                            bool completed = schema.VisitChanges(before, after, visitor);
                            Require(completed == (stop > expected.Length));
                            Require(visitor.Count == Math.Min(stop, expected.Length));
                            visits++;
                        }
                        pairs++;
                    }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException($"{name} {choice} {left} → {right}", error);
                    }
                }
            }
            Require(pairs == 1024 && visits == 3310);
            Console.WriteLine($"{name}　順逆の比較 {pairs} 組、変更の走査 {visits} 回を確認しました。");
        }
    }

    private static IEnumerable<string> Permute(string rest)
    {
        yield return "";
        foreach (char code in rest)
        foreach (string suffix in Permute(rest.Replace(code.ToString(), "")))
            yield return code + suffix;
    }

    private static PriceList Input(string codes, int offset)
        => new(codes.Select((c, i) => new PriceLine(c.ToString(), i == 2 ? null : i + offset)).ToArray());

    private static IEnumerable<Edit> Expected(PriceLine[] before, PriceLine[] after, Choice choice)
    {
        static PriceLine? Find(PriceLine[] side, string code) => side.SingleOrDefault(l => Keys.Equals(l.Code, code));
        bool Keep(PriceLine line) => choice switch
        {
            Choice.Key => Keys.Equals(line.Code, "A"),
            Choice.Filter => Find(before, line.Code)?.Price == 1 || Find(after, line.Code)?.Price == 1,
            _ => true
        };

        var left = before.Where(Keep).ToArray();
        var right = after.Where(Keep).ToArray();
        foreach (var old in left)
            if (Find(right, old.Code) is null)
                yield return new(StructureChangeKind.Removed, Lines.AppendKey(old.Code, Keys),
                    BeforeIndex: Array.IndexOf(before, old));

        foreach (var line in right)
        {
            var path = Lines.AppendKey(line.Code, Keys);
            if (Find(left, line.Code) is not { } old)
            {
                yield return new(StructureChangeKind.Added, path, AfterIndex: Array.IndexOf(after, line));
                continue;
            }
            // 照合では同じキーでも、項目として読む Code の大文字・小文字は区別する。
            // Keys match without regard to case, but Code as a field remains case-sensitive.
            if (choice == Choice.Full && old.Code != line.Code)
                yield return new(StructureChangeKind.Modified, path.AppendMember(nameof(PriceLine.Code)),
                    old.Code, line.Code);
            if (old.Price != line.Price)
                yield return new(StructureChangeKind.Modified, path.AppendMember(nameof(PriceLine.Price)),
                    old.Price, line.Price);
        }

        string oldOrder = string.Concat(left.Where(l => Find(right, l.Code) != null).Select(l => l.Code));
        string newOrder = string.Concat(right.Where(l => Find(left, l.Code) != null).Select(l => l.Code));
        if (!Keys.Equals(oldOrder, newOrder))
            yield return new(StructureChangeKind.Reordered, Lines, BeforeOrder: oldOrder, AfterOrder: newOrder);
    }

    private static bool SameSource(StructureNode? left, StructureNode? right)
        => left is null ? right is null : right != null && left.Path.Equals(right.Path) &&
            Equals(left.Path[1].Key, right.Path[1].Key) && Equals(Value(left), Value(right));

    private static object? Value(StructureNode? node) => node?.Kind == StructureNodeKind.Scalar ? node.Value : null;

    private static StructureChange[] CheckComparison(StructureComparison result, Edit[] expected)
    {
        Require(result.HasChanges == (expected.Length > 0));
        var changes = result.Changes.ToArray();
        Require(changes.Length == expected.Length);
        foreach (var (edit, change) in expected.Zip(changes)) edit.Check(Edit.From(change));
        return changes;
    }

    private sealed record Edit(StructureChangeKind Kind, StructurePath Path, object? Before = null, object? After = null,
        int? BeforeIndex = null, int? AfterIndex = null, string BeforeOrder = "", string AfterOrder = "")
    {
        internal static Edit From(StructureChange change)
            => new(change.Kind, change.Path, Value(change.Before), Value(change.After),
                change.BeforeIndex, change.AfterIndex, string.Concat(change.BeforeOrder), string.Concat(change.AfterOrder));

        internal void Check(Edit actual)
        {
            // Equals は同値キーを同じ位置として扱う。返されたキーの表記も別に検査する。
            // Equals treats equivalent keys as one position. Also check the spelling returned for each key.
            if (this != actual || (Path.Count > 1 && !Equals(Path[1].Key, actual.Path[1].Key)))
                throw new InvalidOperationException($"期待 {this}、実際 {actual}");
        }
    }

    private sealed class Visitor(Edit[] expected, int stop) : IStructureChangeVisitor
    {
        internal int Count { get; private set; }

        public bool Modified<T>(in StructureVisitPath path, T before, T after)
        {
            Require(typeof(T) == (path.ToPath().LastSegment!.MemberId == nameof(PriceLine.Code)
                ? typeof(string) : typeof(int?)));
            return Visit(new(StructureChangeKind.Modified, path.ToPath(), before, after));
        }

        public bool Structural(StructureChange change) => Visit(Edit.From(change));

        private bool Visit(Edit change)
        {
            expected[Count++].Check(change);
            return Count != stop;
        }
    }

    private static void Require(bool condition, [CallerArgumentExpression(nameof(condition))] string? test = null)
    {
        if (!condition) throw new InvalidOperationException(test);
    }
}
