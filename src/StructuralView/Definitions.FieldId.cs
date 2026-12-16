using System.Collections.Immutable;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

public sealed partial class StructureSchema<T>
{
    /// <summary>単一値に、親を移しても変わらない保存用の項目 ID を付けた新しい定義を返します。</summary>
    /// <remarks>名前の付いた項目を指定します。繰り返しの中では All を使います。
    /// 項目 ID は同じスキーマ内の全配置で一意にします。メンバー ID、比較経路、意味 ID は変わりません。</remarks>
    public StructureSchema<T> WithFieldId(StructureSelection<T> field, string id)
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(field);
        var selection = field.Bind(context);
        if (selection.ElementSelectors.Any(selector => !selector.SelectsAll))
            throw new ArgumentException("Use All for every enclosing repeat.", nameof(field));
        if (field is MetadataSelection) _ = Catalog.PrepareView([selection]);
        return Pin(selection.RequireScalar(Catalog), id);
    }

    /// <summary>グループ自体の項目 ID を固定します。子の自動 ID は引き続き経路から決まります。</summary>
    public StructureSchema<T> WithFieldId<TGroup>(StructureGroup<T, TGroup> group, string id)
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(group);
        group.Placement.Validate(context);
        if (!group.Placement.SelectsAll)
            throw new ArgumentException("Use All for every enclosing repeat.", nameof(group));
        return Pin(context.Find(group.Placement.Prefix), id);
    }

    /// <summary>繰り返し自体の項目 ID を固定します。照合方法、キー型、規則 ID は変わりません。</summary>
    public StructureSchema<T> WithFieldId<TElement>(StructureRepeat<T, TElement> repeat, string id)
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(repeat);
        if (repeat.OuterSelectors.Any(selector => !selector.SelectsAll))
            throw new ArgumentException("Use All for every enclosing repeat.", nameof(repeat));
        return Pin(repeat.Validate(context), id);
    }

    private StructureSchema<T> Pin(E.FieldDefinition field, string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (field.MemberId is null || field.Reference.CatalogId != Catalog.Id)
            throw new ArgumentException("Use a named member on its own schema.", nameof(field));
        // 一覧自体がルートなら、先頭の匿名の繰り返しは経路に含めず、各段の要素だけを数える。
        var ancestors = Catalog.GetAncestors(field.Reference).Reverse();
        if (RepeatedElement is not null) ancestors = ancestors.Skip(1);
        var path = new DefinitionPath([.. ancestors.Select(item => item.MemberId), field.MemberId]);
        var next = new DefinitionContext(context.Family, source: context);
        next.SetFieldId(path, id);
        return RepeatedElement is { } definition
            ? FromRepeatedDefinition(Id, definition, next)
            : FromSchema(Id, ReusableSchema(), next);
    }
}

internal sealed partial class DefinitionContext
{
    // Paths here describe declarations, never individual keys, translated names or input values.
    private ImmutableDictionary<string, string> fixedIds = ImmutableDictionary<string, string>.Empty;
    private ImmutableDictionary<string, string?>? removedFieldIds;
    internal bool HasFixedFieldIds => !fixedIds.IsEmpty;
    internal IReadOnlyDictionary<string, string>? FixedFieldIds => HasFixedFieldIds ? fixedIds : null;

    private static string AutomaticId(DefinitionPath path) => "auto:" + string.Join('/',
        path.Steps.Select(step => step is null ? "e" : "m:" + E.FieldPathEncoding.Encode(step)));

    internal void SetFieldId(DefinitionPath path, string id)
        => fixedIds = fixedIds.SetItem(AutomaticId(path), id);

    private void ImportFieldIds(DefinitionPath prefix, DefinitionContext child)
    {
        if (!child.HasFixedFieldIds && child.removedFieldIds is null) return;
        var root = AutomaticId(prefix) + "/";
        foreach (var (path, id) in child.fixedIds)
            fixedIds = fixedIds.Add(root + path["auto:".Length..], id);
        if (child.removedFieldIds is null) return;
        removedFieldIds ??= ImmutableDictionary<string, string?>.Empty;
        foreach (var (path, id) in child.removedFieldIds)
            removedFieldIds = removedFieldIds.SetItem(root + path["auto:".Length..], id);
    }

    private void RemoveFieldId(DefinitionPath path)
    {
        var key = AutomaticId(path);
        removedFieldIds = (removedFieldIds ?? ImmutableDictionary<string, string?>.Empty)
            .Add(key, fixedIds.GetValueOrDefault(key));
        fixedIds = fixedIds.Remove(key);
    }

    internal void RequireAvailableIds<T>(E.FieldCatalog<T> catalog)
    {
        if (removedFieldIds is null) return;
        foreach (var (path, id) in removedFieldIds)
            if (catalog.TryGetField(new(catalog.Id, new(id ?? path)), out _))
                throw new ArgumentException("Cannot reuse a removed field ID: " + (id ?? path));
    }

    private void CopyFieldIdsTo(DefinitionPath prefix, DefinitionContext local)
    {
        if (!HasFixedFieldIds) return;
        var root = AutomaticId(prefix) + "/";
        foreach (var (path, id) in fixedIds)
            if (path.StartsWith(root, StringComparison.Ordinal))
                local.fixedIds = local.fixedIds.SetItem("auto:" + path[root.Length..], id);
    }

    // A generated selection can be built before a repeat or its predicate field is pinned.
    // Only handles with verified declarations can be rebound. Saved IDs are never remapped.
    internal E.ElementSelector Rebind(DefinitionContext source, E.ElementSelector selector)
    {
        if (ReferenceEquals(source.fixedIds, fixedIds)) return selector;
        return selector.Rebind(Resolve(selector.Scope),
            selector.ConditionField is { } field ? Resolve(field) : null);

        E.FieldReference Resolve(E.FieldReference reference)
        {
            string path = reference.FieldId.Value;
            foreach (var (original, id) in source.fixedIds)
                if (id == path) { path = original; break; }
            var current = fixedIds.GetValueOrDefault(path, path);
            return current == reference.FieldId.Value ? reference : new(reference.CatalogId, new(current));
        }
    }
}
