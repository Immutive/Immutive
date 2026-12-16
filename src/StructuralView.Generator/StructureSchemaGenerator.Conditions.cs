using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Immutive.StructuralView.Generator;

public sealed partial class StructureSchemaGenerator
{
    // 親の配置とメンバー番号を型に連ねる。共有した定義や再帰の深さごとに
    // メンバーを生成し直さず、利用側がたどった経路だけが閉じた型になる。
    private static string Scope(Node node, PathRole role, int index)
    {
        var parent = role == PathRole.Root ? PathName(node, role) : AvailableName(node, "TScope");
        return $"Step{index}<{parent}>";
    }

    private static string Condition(bool self, string item, string value, string scope) => self
        ? $"RootCondition<{value}, {scope}>" : $"Condition<{item}, {value}, {scope}>";

    private static string GroupName(Node node, bool self)
        => AvailableName(node, (self ? "RootFilter" : "Filter") + node.Index);

    private static string ConditionGroup(Node node, bool self, string item, string scope)
        => $"{GroupName(node, self)}<{(self ? "" : item + ", ")}{scope}>";

    private static void EmitConditions(StringBuilder b, Node root, IReadOnlyList<Node> nodes, Node[] repeated,
        Action<string, string, string> property)
    {
        // 同じ親の第 n メンバーは一つしかないため、番号ごとに印を一つ共有する。
        var steps = nodes.SelectMany(n => n.Members.Select((m, index) => m.Child is null ? -1 : index));
        foreach (var index in steps.Where(i => i >= 0).Distinct().OrderBy(i => i))
            b.AppendLine("    /// <summary>型付きの経路を一段進めます。</summary>")
                .AppendLine($"    public readonly struct Step{index}<TParent> {{ }}");

        bool self = repeated.Contains(root);
        if (self)
        {
            // 自己再帰するルートの未選択の項目を、親の値として Select できないようにする。
            string field = $"{Api}StructureField<{TypeName(root.Type)}, TValue>";
            b.AppendLine("    /// <summary>ルートと同じ型の要素に適用する条件項目です。</summary>")
                .AppendLine("    public readonly struct RootCondition<TValue, TScope> {")
                .AppendLine($"        internal RootCondition({field} field) => Field = field;")
                .AppendLine($"        internal {field} Field {{ get; }}")
                .AppendLine("    }");
            EmitGroups([root], true);
        }
        if (repeated.Any(n => n != root))
        {
            var field = $"{Api}StructureField<TItem, TValue>";
            b.AppendLine("    /// <summary>共通の項目定義と、条件を指定する繰り返しの型を持ちます。</summary>")
                .AppendLine($"    public sealed class Condition<TItem, TValue, TScope> : {field} {{")
                .AppendLine($"        internal Condition({field} field) : base(field) {{ }}")
                .AppendLine("    }");
            EmitGroups(repeated.Where(n => n != root), false);
        }

        void EmitGroups(IEnumerable<Node> items, bool rootItem)
        {
            var pending = new Queue<Node>(items);
            var groups = new HashSet<Node>();
            while (pending.Count != 0)
            {
                foreach (var member in pending.Dequeue().Members)
                    if (member.Kind == Kind.Group && groups.Add(member.Child!)) pending.Enqueue(member.Child!);
            }
            foreach (var node in nodes.Where(groups.Contains))
            {
                var item = rootItem ? TypeName(root.Type) : AvailableName(node, "TItem");
                var scope = AvailableName(node, "TScope");
                var schema = AvailableName(node, "_schema");
                var path = AvailableName(node, "_path");
                var definition = $"{Api}StructureSchema<{item}>";
                b.AppendLine("    /// <summary>一つの要素内で条件に使えるグループです。</summary>")
                    .AppendLine($"    public readonly struct {ConditionGroup(node, rootItem, item, scope)} {{")
                    .AppendLine($"        private readonly {definition} {schema};")
                    .AppendLine($"        private readonly string[] {path};")
                    .AppendLine($"        internal {GroupName(node, rootItem)}({definition} schema, string[] path) => ({schema}, {path}) = (schema, path);");
                foreach (var member in node.Members)
                {
                    var target = PropertyName(node, member);
                    var ids = $"[.. {path}, {Literal(member.Id)}]";
                    if (member.Kind == Kind.Scalar)
                    {
                        var value = TypeName(member.Type);
                        // memberIds を明示し、式ツリーを使うオーバーロードの型解決を不要にする。
                        property(Condition(rootItem, item, value, scope), target,
                            $"new({schema}.GetField<{value}>(memberIds: {ids}))");
                    }
                    else if (member.Kind == Kind.Group)
                        property(ConditionGroup(member.Child!, rootItem, item, scope), target, $"new({schema}, {ids})");
                }
                b.AppendLine("    }");
            }
        }
    }
}
