// Input: Units at bin b | 棚 b の在庫数
// Try: Look up B from the root and from the bins group. Both paths lead to the original lower-case key b. | ルートと棚一覧から B を検索します。どちらも入力時の小文字のキー b に到達します。
using Immutive.StructuralView;

namespace Scenarios.Case10;

internal sealed record Store(Bin[] Bins);
internal sealed record Bin(string Code, int Units);

public static class Example
{
    public static string Run(int input)
    {
        var codes = StringComparer.OrdinalIgnoreCase;
        var bin = StructureSchema.Define<Bin>("bin", b => b.Scalar(nameof(Bin.Units), x => x.Units));
        var store = StructureSchema.Define<Store>("store", b =>
            b.Repeat(nameof(Store.Bins), s => s.Bins, x => x.Code, bin, codes, "code"));
        var tree = store.Read(new Store([new("a", 10), new("b", input)]));

        // Reuse the matching policy when building the lookup key.
        // 検索用のキーにも定義と同じ照合規則を使う。
        var bins = StructurePath.Root.AppendMember(nameof(Store.Bins));
        var path = bins.AppendKey("B", codes, "code").AppendMember(nameof(Bin.Units));
        var relative = path.RelativeTo(bins);
        if (!tree.TryGetNode(bins, out var group) || !group.TryGetNode(relative, out var found) ||
            !tree.TryGetNode(path, out var absolute) || !ReferenceEquals(found, absolute) || found.Path[1].Key is not "b")
            throw new InvalidOperationException("Both paths must reach bin b.");
        return $"{relative} → {found.Path} = {found.Value}";
    }
}
