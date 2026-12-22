using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

/// <summary>保存先の列ごとに取り出せる、入力値や取得関数を含まない選択の指定です。</summary>
/// <remarks>列から再構成した指定は復元時にまとめて検査します。順序は選択番号に対応します。</remarks>
public sealed class StructureSelectionParts
{
    /// <summary>保存した形式の版、ルートのスキーマ ID と選択順を指定します。項目の一覧はコピーします。</summary>
    public StructureSelectionParts(int version, string schemaId, IReadOnlyList<StructureSelectionField> fields)
    {
        ArgumentNullException.ThrowIfNull(schemaId);
        ArgumentNullException.ThrowIfNull(fields);
        Version = version;
        SchemaId = schemaId;
        Fields = Array.AsReadOnly(fields.ToArray());
    }

    internal StructureSelectionParts(string schemaId, StructureSelectionField[] owned)
    {
        Version = E.FieldSelectionSnapshot.CurrentVersion;
        SchemaId = schemaId;
        Fields = Array.AsReadOnly(owned);
    }

    /// <summary>選択の保存形式の版です。スキーマやキーの版から独立しています。</summary>
    public int Version { get; }
    /// <summary>選択に使ったルートのスキーマ ID です。</summary>
    public string SchemaId { get; }
    /// <summary>選択順の項目です。同じ項目に対する異なる要素指定を区別します。</summary>
    public IReadOnlyList<StructureSelectionField> Fields { get; }
}

/// <summary>選択した単一値と、その位置に達するまでの繰り返しごとの指定です。</summary>
public sealed class StructureSelectionField
{
    /// <summary>項目の所属スキーマ ID と項目 ID を指定します。要素指定の一覧はコピーします。</summary>
    public StructureSelectionField(string schemaId, string fieldId, IReadOnlyList<StructureSelectionElement> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        SchemaId = schemaId;
        FieldId = fieldId;
        Elements = Array.AsReadOnly(elements.ToArray());
    }

    /// <summary>項目の所属スキーマ ID です。ルートと異なることがあります。</summary>
    public string SchemaId { get; }
    /// <summary>単一値の項目 ID です。</summary>
    public string FieldId { get; }
    /// <summary>外側から内側への要素指定です。繰り返しを通らない項目では空です。</summary>
    public IReadOnlyList<StructureSelectionElement> Elements { get; }

    internal StructureSelectionField(E.FieldReference reference, StructureSelectionElement[] owned)
    {
        SchemaId = reference.CatalogId.Value;
        FieldId = reference.FieldId.Value;
        Elements = Array.AsReadOnly(owned);
    }

    internal E.SavedFieldSelection ToSaved()
    {
        var reference = new E.FieldReference(new(SchemaId), new(FieldId));
        var saved = new E.SavedElementSelector[Elements.Count];
        for (int i = 0; i < saved.Length; i++)
            saved[i] = (Elements[i] ?? throw new ArgumentException("Missing element selector.")).ToSaved();
        return new(reference, saved);
    }
}

/// <summary>保存できる要素の指定方法です。要素どうしの照合方法は別に保存します。</summary>
public enum StructureSelectionKind
{
    /// <summary>全要素。</summary>
    All = 1,
    /// <summary>元の位置による指定。</summary>
    ByIndex = 2,
    /// <summary>キーによる指定。矩形配列では座標を保存します。</summary>
    ByKey = 3
}

/// <summary>選択したキーを元の型に復元するための保存値です。</summary>
/// <param name="CodecId">キーの符号化方式の ID。</param>
/// <param name="Version">符号化方式の版。</param>
/// <param name="Payload">符号化された値。空白を含めてそのまま保存します。</param>
public sealed record StructureSelectionKey(string CodecId, int Version, string Payload);

/// <summary>一つの繰り返しに対して保存した要素指定と照合規則です。</summary>
/// <param name="SchemaId">繰り返しの所属スキーマ ID。</param>
/// <param name="FieldId">繰り返しの項目 ID。</param>
/// <param name="Kind">全要素、位置、キーのいずれか。</param>
/// <param name="Repetition">保存時の要素の照合方法。</param>
/// <param name="KeyPolicyId">宣言されたキー規則の ID。未指定なら null。</param>
/// <param name="Index">ByIndex の場合の 0 始まりの位置。他の場合は null。</param>
/// <param name="Key">ByKey の場合のキー。他の場合は null。</param>
public sealed record StructureSelectionElement(string SchemaId, string FieldId, StructureSelectionKind Kind,
    StructureRepeatKind Repetition, string? KeyPolicyId, int? Index = null, StructureSelectionKey? Key = null)
{
    internal static StructureSelectionElement FromSaved(E.EncodedElement element)
    {
        var match = element.Repetition;
        var repetition = match.Kind switch
        {
            E.GroupKind.Sequence => StructureRepeatKind.Sequence,
            E.GroupKind.KeyedSequence => StructureRepeatKind.KeyedSequence,
            E.GroupKind.Map => StructureRepeatKind.Map,
            E.GroupKind.Set => StructureRepeatKind.Set,
            _ => throw new InvalidOperationException("Invalid matching rule.")
        };
        return new(element.Scope.CatalogId.Value, element.Scope.FieldId.Value,
            element.Kind, repetition, match.KeyPolicyId, element.Index, element.Key);
    }

    internal E.SavedElementSelector ToSaved()
    {
        var repetition = Repetition switch
        {
            StructureRepeatKind.Sequence => E.GroupKind.Sequence,
            StructureRepeatKind.KeyedSequence => E.GroupKind.KeyedSequence,
            StructureRepeatKind.Map => E.GroupKind.Map,
            StructureRepeatKind.Set => E.GroupKind.Set,
            _ => throw new ArgumentException("Invalid matching rule.")
        };
        return new(new(new(SchemaId), new(FieldId)), Kind, new(repetition, KeyPolicyId), Index, Key);
    }
}

public sealed partial class StructureSchema<T>
{
    private E.PreparedFieldSelection<T> RequireSelectionForExport()
    {
        var prepared = PreparedSelection ?? throw new InvalidOperationException("Select fields before saving a selection.");
        E.FieldSelectionSnapshot.RequireText(Id);
        return prepared;
    }

    /// <summary>選択した項目と要素の指定を、保存先の列に分けて扱える形で取得します。</summary>
    /// <exception cref="NotSupportedException">条件関数や、保存できないキー、識別子を含みます。</exception>
    public StructureSelectionParts ExportSelection()
        => new(Id, RequireSelectionForExport().Export<StructureSelectionField, StructureSelectionElement>(
            static (reference, elements) => new(reference, elements), StructureSelectionElement.FromSaved));

    /// <summary>保存した項目と要素指定を現在の定義に照合し、すべて有効な場合だけ選択を復元します。</summary>
    /// <remarks>入力値は読みません。キー規則 ID が双方で未指定の場合、関数の意味は検査できません。</remarks>
    /// <exception cref="StructureSelectionRestoreException">保存データ全体または一つ以上の指定を復元できません。</exception>
    public StructureSchema<T> RestoreSelectionParts(StructureSelectionParts parts)
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Version != E.FieldSelectionSnapshot.CurrentVersion || parts.SchemaId != Id)
            throw new StructureSelectionRestoreException("The selection version or schema ID does not match.", nameof(parts));
        if (parts.Fields.Count == 0)
            throw new StructureSelectionRestoreException("No selected fields.", nameof(parts));

        // 列の不備と、現在の定義との不整合や重複を同時に報告する。番号は常に保存時のもの。
        var saved = new E.SavedFieldSelection[parts.Fields.Count];
        List<StructureSelectionError>? errors = null;
        int[]? positions = null;
        int count = 0;
        for (int i = 0; i < parts.Fields.Count; i++)
        {
            var field = parts.Fields[i];
            try
            {
                ArgumentNullException.ThrowIfNull(field);
                saved[count] = field.ToSaved();
                if (positions is not null) positions[count] = i;
                count++;
            }
            catch (ArgumentException error)
            {
                positions ??= Enumerable.Range(0, parts.Fields.Count).ToArray();
                (errors ??= []).Add(new(i, field?.SchemaId, field?.FieldId, error.Message));
            }
        }
        if (count > 0)
        {
            if (count != saved.Length) Array.Resize(ref saved, count);
            try
            {
                var prepared = Catalog.Restore(new(parts.Version, saved));
                if (errors is null) return Selected(prepared);
            }
            catch (E.FieldSelectionRestoreException failure)
            {
                if (errors is null) throw new StructureSelectionRestoreException(failure, nameof(parts));
                foreach (var problem in failure.Errors)
                    errors.Add(new(problem.SelectionIndex is int i ? positions![i] : null,
                        problem.Reference?.CatalogId.Value, problem.Reference?.FieldId.Value, problem.Message));
            }
        }
        throw new StructureSelectionRestoreException(errors!.OrderBy(e => e.SelectionIndex).ToArray(), nameof(parts));
    }
}
