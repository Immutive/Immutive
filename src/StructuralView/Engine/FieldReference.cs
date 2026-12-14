namespace Immutive.StructuralView.Engine;

/// <summary>論理カタログの名前空間を識別する値です。文字列を序数で比較します。</summary>
internal sealed record CatalogId
{
    /// <summary>空白だけの値を除く、空でない識別子を指定します。</summary>
    public CatalogId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    /// <summary>正規化や翻訳を行わない元の識別子です。</summary>
    public string Value { get; }
}

/// <summary>単一カタログ内でフィールド、グループ、繰り返しを識別する値です。文字列を序数で比較します。</summary>
internal sealed record FieldId
{
    /// <summary>空白だけの値を除く、空でない識別子を指定します。</summary>
    public FieldId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    /// <summary>正規化や翻訳を行わない元の識別子です。</summary>
    public string Value { get; }
}

/// <summary>所属カタログとカタログ内の識別子を組み合わせた完全修飾参照です。</summary>
internal sealed record FieldReference
{
    /// <summary>所属カタログとその中の識別子を指定します。存在確認はカタログ照合時に行います。</summary>
    public FieldReference(CatalogId catalogId, FieldId fieldId)
    {
        ArgumentNullException.ThrowIfNull(catalogId);
        ArgumentNullException.ThrowIfNull(fieldId);
        CatalogId = catalogId;
        FieldId = fieldId;
    }

    /// <summary>所属カタログの識別子です。</summary>
    public CatalogId CatalogId { get; }

    /// <summary>カタログ内の識別子です。</summary>
    public FieldId FieldId { get; }
}
