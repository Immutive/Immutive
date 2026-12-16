using System.Diagnostics.CodeAnalysis;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

public sealed partial class StructureSchema<T>
{
    /// <summary>スキーマ ID と項目 ID の組で定義を探します。入力値は読みません。</summary>
    /// <remarks>追加した項目には、その項目の StructureFieldInfo.SchemaId を指定してください。</remarks>
    public bool TryGetField(string schemaId, string fieldId, [NotNullWhen(true)] out StructureFieldInfo? field)
    {
        Catalog.TryGetField(new E.FieldReference(new(schemaId), new(fieldId)), out var found);
        return TryDescribe(found, out field);
    }

    /// <summary>選択した範囲の変更から元の項目を取得します。並べ替えは繰り返しの定義を返します。</summary>
    /// <remarks>全体比較や別の定義による比較など、選択元を特定できない場合は false を返します。</remarks>
    public bool TryGetField(StructureChange change, [NotNullWhen(true)] out StructureFieldInfo? field)
    {
        ArgumentNullException.ThrowIfNull(change);
        Catalog.TryGetField(change.Inner, out var found);
        return TryDescribe(found, out field);
    }

    /// <summary>選択した範囲の表示項目から、表示名や表示順に依存せずに元の項目を取得します。</summary>
    /// <remarks>ルートや合成した見出しなど、選択元を特定できない場合は false を返します。</remarks>
    public bool TryGetField(StructureDisplayNode node, [NotNullWhen(true)] out StructureFieldInfo? field)
    {
        ArgumentNullException.ThrowIfNull(node);
        Catalog.TryGetField(node.Inner, out var found);
        return TryDescribe(found, out field);
    }

    private bool TryDescribe(E.FieldDefinition? found, [NotNullWhen(true)] out StructureFieldInfo? field)
    {
        field = found is null ? null : Describe(found);
        return field is not null;
    }

    /// <summary>指定した項目を含めず、直上の親から最上位の項目まで順に列挙します。</summary>
    public IEnumerable<StructureFieldInfo> GetAncestors(StructureFieldInfo field)
    {
        ArgumentNullException.ThrowIfNull(field);
        ValidateMetadataParent(field);
        return Parents();

        IEnumerable<StructureFieldInfo> Parents()
        {
            if (Catalog.GetParent(field.Inner.Reference) is not { } parent) yield break;
            // 最初の親を取得した後は、そこにある祖先の定義を使う。
            for (StructureFieldInfo? current = Describe(parent); current is not null; current = GetParent(current))
                yield return current;
        }
    }
}
