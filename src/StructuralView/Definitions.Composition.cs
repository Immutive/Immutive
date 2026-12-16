using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

public sealed partial class StructureSchema<T>
{
    /// <summary>入力変換を追加したスキーマを返します。変換は値が必要になったときに一度だけ実行されます。</summary>
    /// <remarks>項目のIDと表示規則は維持します。選択済みの場合は先に完全なスキーマを変換してください。</remarks>
    public StructureSchema<TInput> MapSource<TInput>(Func<TInput, T> map)
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(map);
        var mapped = Catalog.MapSource(map);
        var mappedContext = new DefinitionContext(new object(), source: context);
        return StructureSchema<TInput>.FromCatalog(mapped, mappedContext);
    }

    internal static StructureSchema<T> FromCatalog(E.FieldCatalog<T> catalog, DefinitionContext context)
        => new(catalog, context, null, catalog.InspectStructure, catalog.CompareStructure);

    /// <summary>既存スキーマのルートへ、独立した識別子を持つ項目を追加します。</summary>
    /// <remarks>追加の定義コールバックは一度だけ実行します。入力は読みません。</remarks>
    public StructureSchema<T> Extend(string additionId, Action<StructureBuilder<T>> define)
    {
        RequireComplete();
        ArgumentException.ThrowIfNullOrWhiteSpace(additionId);
        ArgumentNullException.ThrowIfNull(define);
        var next = new DefinitionContext(context.Family, source: context);
        var extraContext = new DefinitionContext(context.Family);
        var schema = E.FieldSchema<T>.Define(builder => define(new(builder, extraContext, next)));
        var extra = FromSchema(additionId, schema, extraContext);
        return AttachView(extra, next);
    }

    /// <summary>指定した繰り返しの各要素へ、計算項目や子グループを追加します。</summary>
    /// <remarks>選択条件付きの配置は指定できません。入れ子では外側をAllで指定します。既存の要素とキーを共有し、追加項目を読むまでGetterを呼びません。</remarks>
    public StructureSchema<T> Extend<TElement>(StructureRepeat<T, TElement> repeat, string additionId,
        Action<StructureBuilder<TElement>> define)
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(repeat);
        ArgumentException.ThrowIfNullOrWhiteSpace(additionId);
        ArgumentNullException.ThrowIfNull(define);
        var scope = RepeatScope(repeat);
        var extraContext = new DefinitionContext(scope.Existing.Context.Family);
        var schema = E.FieldSchema<TElement>.Define(builder => define(new(builder, extraContext)));
        var extra = StructureSchema<TElement>.FromSchema(additionId, schema, extraContext);
        return AttachView(repeat, scope, extra);
    }

    /// <summary>繰り返しの外にあるグループへ、入力ルートから計算する項目を追加します。</summary>
    /// <remarks>Getterにはこのスキーマの入力ルートが渡ります。親グループがnullの場合、追加項目は評価しません。返されたフィールドはそのままSelectできます。</remarks>
    public StructureSchema<T> Extend<TGroup>(StructureGroup<T, TGroup> group, string additionId,
        Action<StructureBuilder<T>> define)
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(group);
        ArgumentException.ThrowIfNullOrWhiteSpace(additionId);
        ArgumentNullException.ThrowIfNull(define);
        var parent = GroupScope(group);
        var next = new DefinitionContext(context.Family, source: context);
        var extraContext = new DefinitionContext(context.Family);
        var schema = E.FieldSchema<T>.Define(builder => define(new(builder, extraContext, next, group.Placement.Prefix)));
        var extra = FromSchema(additionId, schema, extraContext);
        return AttachGroup(group, parent, extra, next);
    }

    private E.FieldDefinition GroupScope<TGroup>(StructureGroup<T, TGroup> group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.Placement.Validate(context);
        if (group.Placement.HasElementSelectors || group.Placement.Prefix.Steps.Contains(null))
            throw new ArgumentException("Extend the group on the schema of the repeated element.", nameof(group));
        return context.Find(group.Placement.Prefix);
    }

    private StructureSchema<T> AttachGroup<TGroup>(StructureGroup<T, TGroup> group, E.FieldDefinition parent,
        StructureSchema<T> extra, DefinitionContext next)
    {
        var extraContext = extra.Context;
        extra.RequireDistinctMembers(Catalog.GetChildren(parent.Reference));
        var existing = context.ChildSchema(group.Placement.Prefix, () => group.Definition);
        existing.Context.RequireAvailable(extraContext);
        next.ImportPlacementMembers(group.Placement.Prefix, extraContext);
        next.ImportRules(group.Placement.Prefix, extraContext);
        return FromCatalog(Catalog.AttachObject(parent, extra.Catalog), next);
    }

    private void RequireDistinctMembers(IEnumerable<E.FieldDefinition> existing)
    {
        // 手書きと生成では、既に登録済みのメンバー ID を利用する。
        if (!context.IsReflected)
        {
            context.RequireDistinctMembers(existing);
            return;
        }
        var names = existing.Select(field => field.MemberId).ToHashSet(StringComparer.Ordinal);
        var added = Catalog.GetChildren().ToArray();
        if (added.Length == 0) throw new ArgumentException("Add at least one field.");
        foreach (var field in added)
            if (!names.Add(field.MemberId)) throw new ArgumentException("Duplicate member at this placement: " + field.MemberId);
    }
}

internal sealed partial class DefinitionContext
{
    internal void RequireDistinctMembers(IEnumerable<E.FieldDefinition> existing)
    {
        if (members.Count == 0) throw new ArgumentException("Add at least one field.");
        foreach (var field in existing)
            if (field.MemberId is { } id && members.ContainsKey(id))
                throw new ArgumentException("Duplicate member at this placement: " + id);
    }

    private readonly Dictionary<string, object> placedChildren = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DefinitionMember> placedMembers = new(StringComparer.Ordinal);

    internal void IncludeMembers(DefinitionContext extra)
    {
        RequireAvailable(extra);
        foreach (var pair in extra.members) members.Add(pair.Key, pair.Value);
    }

    internal void SetChildSchema<T>(DefinitionPath path, StructureSchema<T> child)
        => placedChildren[PathKey(path)] = child;

    internal void ImportPlacementMembers(DefinitionPath prefix, DefinitionContext extra)
    {
        foreach (var pair in extra.members)
            placedMembers.Add(PathKey(prefix.Concat(DefinitionPath.Members([pair.Key]))), pair.Value);
    }

    private static string PathKey(DefinitionPath path)
        => string.Concat(path.Steps.Select(step => step is null ? "e;" : $"m{step.Length}:{step};"));
}
