using System.Collections.Immutable;

namespace Immutive.StructuralView;

public sealed partial class StructureSchema<T>
{
    /// <summary>直下の単一値を定義から除外した新しいスキーマを返します。</summary>
    /// <remarks>
    /// 除外した ID は同じ階層で再登録できません。キーを兼ねる項目を値から除外しても、
    /// そのキーは照合と行の識別に使われます。選択より前に変換してください。
    /// </remarks>
    public StructureSchema<T> Without<TValue>(StructureField<T, TValue> field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var original = TransformableSchema();
        field.Validate(context);
        if (field.Path.Steps is not [string id])
            throw new ArgumentException("Use a scalar directly on this schema.", nameof(field));
        var next = new DefinitionContext(context.Family, source: context);
        next.RemoveScalar(id, field.Path);
        return FromSchema(Id, original.Without(id), next);
    }

    private Engine.FieldSchema<T> TransformableSchema()
    {
        var original = ReusableSchema();
        if (context.IsReflected && IsRecursive)
            throw new NotSupportedException("Transforming recursive reflection schemas is not supported.");
        return original;
    }
}

internal sealed partial class DefinitionContext
{
    // 保存済みの選択は取得関数を持たない。同じ経路の別項目へ誤って復元しないようにする。
    private ImmutableHashSet<string>? removedIds;
    internal bool IsReflected => reflection;

    internal void RemoveScalar(string id, DefinitionPath path)
    {
        members.Remove(id);
        fieldRules.Remove(RuleKey(path));
        removedIds = (removedIds ?? ImmutableHashSet<string>.Empty).Add(id);
    }

    private void AddMember(string id, DefinitionMember member)
    {
        RequireAvailable(id);
        members.Add(id, member);
    }

    internal void RequireAvailable(DefinitionContext additions)
    {
        foreach (var id in additions.members.Keys) RequireAvailable(id);
    }

    private void RequireAvailable(string id)
    {
        if (removedIds?.Contains(id) == true)
            throw new ArgumentException("Cannot reuse a removed member ID: " + id, nameof(id));
    }
}
