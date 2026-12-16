using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Immutive.StructuralView.Generator;

public sealed partial class StructureSchemaGenerator
{
    private sealed partial class ModelGraph
    {
        private static bool IsSequenceCandidate(ITypeSymbol item) =>
            item is IArrayTypeSymbol || item is INamedTypeSymbol type && IsCollection(type);

        // 各段の宣言型を残す。Count や Capacity など、コンテナの公開項目は展開しない。
        private bool BuildSequence(Member member, ITypeSymbol item)
        {
            var nested = new List<ITypeSymbol> { item };
            member.Nested = nested;
            while (true)
            {
                output.CancellationToken.ThrowIfCancellationRequested();
                var (next, mapKey, isSet) = Elements(item);
                if (next is null || mapKey is not null || isSet || nested.Count >= 32)
                    return Reject();
                nested.Add(next);
                if (ScalarElement(next))
                {
                    if (next is INamedTypeSymbol scalar && Shape(scalar) is true && FindKey(scalar, Members(scalar)) is not null)
                        return Reject();
                    return true;
                }
                if (IsSequenceCandidate(next))
                {
                    item = next;
                    continue;
                }

                if (next is not INamedTypeSymbol group || next.NullableAnnotation == NullableAnnotation.Annotated ||
                    IsNullable(next) || IsFlags(next)) return Reject();
                member.Child = Build(group, member.Symbol);
                if (member.Child is null) return false;
                // 途中で組み立て中の宣言に戻ると、要素定義を完成させることができない。
                var visited = new HashSet<Node>();
                return !ReachesActive(member.Child) || Reject();

                bool ReachesActive(Node node) => node.Active ||
                    visited.Add(node) && node.Members.Any(m => m.Child is { } child && ReachesActive(child));
            }

            bool Reject()
            {
                Error(Unsupported, member.Symbol, "入れ子の一覧は各段を位置で照合し、最後に単一値かオブジェクトを指定してください。特殊な照合や再帰には中間のレコードを使用できます。");
                return false;
            }
        }
    }

    private static void AppendSequence(StringBuilder b, Member member, int index, int depth = 0)
    {
        var nested = member.Nested!;
        var last = depth == nested.Count - 2;
        var key = last ? member.Child?.Key : null;
        var scalar = last && member.Child is null;
        b.Append(Api).Append("StructureSchema.").Append(scalar ? "SequenceValues<" : "Sequence<")
            .Append(TypeName(nested[depth])).Append(", ").Append(TypeName(nested[depth + 1]));
        if (key is not null) b.Append(", ").Append(TypeName(MemberType(key)));
        b.Append(">(").Append(Literal(member.Id)).Append(", ");
        if (!last)
        {
            AppendSequence(b, member, index, depth + 1);
            b.Append(", ");
        }
        else if (member.Child is { } child)
        {
            if (key is not null) b.Append("key").Append(child.Index).Append(", ");
            b.Append("node").Append(child.Index).Append(".Value.Schema, ");
        }
        b.Append("out B").Append(index).Append('_').Append(depth);
        if (scalar && member.ValueLabel is not null) b.Append(", valueLabel: ").Append(member.ValueLabel);
        if (key is not null && member.KeyLabel is not null) b.Append(", keyLabel: ").Append(member.KeyLabel);
        b.Append(')');
    }

    private static string SequencePath(Node node, int index, int depth, string? scope)
        => $"Nested{node.Index}_{index}_{depth}" + (scope is null ? "" : $"<{scope}>");

    private static void EmitSequences(StringBuilder b, string model, Node node, int index, string storage)
    {
        var member = node.Members[index];
        var nested = member.Nested!;
        var scope = member.Child is null ? null : "TScope";
        for (int depth = 0; depth < nested.Count - 1; depth++)
        {
            var name = SequencePath(node, index, depth, null);
            var raw = $"{Api}StructureRepeat<{model}, {TypeName(nested[depth])}>";
            var next = depth < nested.Count - 2 ? SequencePath(node, index, depth + 1, scope)
                : member.Child is null ? $"Values<{TypeName(nested[depth + 1])}>" : $"{PathName(member.Child, PathRole.Sequence)}<{scope}>";
            var items = $"{storage}.B{index}_{depth}";
            b.AppendLine("    /// <summary>この段の範囲を決めてから、次の一覧の要素を選びます。</summary>")
                .AppendLine($"    public readonly struct {SequencePath(node, index, depth, scope)} {{");
            AppendSource(b, node, name, raw, "Source");
            b.AppendLine("        /// <summary>この段にある全要素を対象にします。</summary>")
                .AppendLine($"        public {next} All() => new(Source.All().Repeat({items}));")
                .AppendLine("        /// <summary>この段の要素を位置で指定します。</summary>")
                .AppendLine($"        public {next} ByIndex(int index) => new(Source.ByIndex(index).Repeat({items}));")
                .AppendLine("    }");
        }
    }
}
