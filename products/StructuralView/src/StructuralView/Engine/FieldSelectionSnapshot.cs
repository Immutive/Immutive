using System.Text.Json.Serialization;

namespace Immutive.StructuralView.Engine;

/// <summary>入力データや表示設定を含まない、保存用の選択とその形式の版です。</summary>
/// <remarks>版と選択順を保って保存します。読み込んだ内容はカタログで検証してから使います。</remarks>
internal sealed class FieldSelectionSnapshot
{
    internal const int CurrentVersion = 2;

    // A serializer could replace a lone surrogate and silently select a different field or key.
    internal static string RequireText(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (!char.IsSurrogate(value[i])) continue;
            if (!char.IsSurrogatePair(value, i))
                throw new NotSupportedException("Saved identifiers and string keys must contain well-formed UTF-16.");
            i++;
        }
        return value;
    }

    internal static FieldReference RequireReference(FieldReference reference)
    {
        RequireText(reference.CatalogId.Value);
        RequireText(reference.FieldId.Value);
        return reference;
    }

    /// <summary>保存した版と選択順を指定します。</summary>
    public FieldSelectionSnapshot(int version, IReadOnlyList<SavedFieldSelection> selections)
    {
        ArgumentNullException.ThrowIfNull(selections);
        Version = version;
        Selections = Array.AsReadOnly(selections.ToArray());
    }

    /// <summary>選択データの形式の版です。アプリのカタログの版とは独立しています。</summary>
    public int Version { get; }

    /// <summary>選択した順序のフィールドです。</summary>
    public IReadOnlyList<SavedFieldSelection> Selections { get; }
}

/// <summary>完全修飾された項目と、外側から内側への繰り返し指定を保存します。</summary>
internal sealed class SavedFieldSelection
{
    /// <summary>対象と順序付きの繰り返し指定を保存データから組み立てます。</summary>
    public SavedFieldSelection(FieldReference reference, IReadOnlyList<SavedElementSelector> elementSelectors)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(elementSelectors);
        Reference = reference;
        ElementSelectors = Array.AsReadOnly(elementSelectors.ToArray());
    }

    /// <summary>対象の単一値を識別します。</summary>
    public FieldReference Reference { get; }

    /// <summary>各繰り返しの指定です。繰り返しがなければ空です。</summary>
    public IReadOnlyList<SavedElementSelector> ElementSelectors { get; }
}

// 保存可能性とキーの符号化は、JSON と保存部品で共通に検査する。
internal readonly record struct EncodedElement(FieldReference Scope, StructureSelectionKind Kind,
    FieldRepetition Repetition, int? Index = null, StructureSelectionKey? Key = null)
{
    internal SavedElementSelector ToSaved()
        => new(Scope, Kind, new(Repetition.Kind, Repetition.KeyPolicyId), Index, Key);
}

// All selects a whole collection, but still depends on how two inputs are aligned.
// A null policy ID is an explicit absence of a claim about the key semantics.
internal sealed record SavedElementMatch([property: JsonRequired] GroupKind Kind,
    [property: JsonRequired] string? KeyPolicyId);

/// <summary>保存された繰り返し指定です。種別とデータの整合は復元時に検証します。</summary>
/// <param name="Scope">対象の繰り返しの完全修飾参照。</param>
/// <param name="Kind">保存された指定方法。</param>
/// <param name="Index">ByIndex のときだけ指定する 0 始まりの位置。</param>
/// <param name="Key">ByKey のときだけ指定する保存用キー。</param>
/// <param name="Match">この位置の照合方法。形式 1 のときだけ省略されます。</param>
internal sealed record SavedElementSelector(FieldReference Scope, StructureSelectionKind Kind,
    SavedElementMatch? Match, int? Index = null, StructureSelectionKey? Key = null);

/// <summary>復元できない選択の位置と理由です。設定全体の不備では位置と参照は null です。</summary>
/// <param name="SelectionIndex">保存された選択の 0 始まりの位置。</param>
/// <param name="Reference">対象の項目。特定できない場合は null。</param>
/// <param name="Message">原因の説明。プログラムでの識別には使用しません。</param>
internal sealed record FieldSelectionError(int? SelectionIndex, FieldReference? Reference, string Message);

/// <summary>無効な選択があるため設定全体を復元できなかったことを示します。</summary>
internal sealed class FieldSelectionRestoreException : ArgumentException
{
    internal FieldSelectionRestoreException(IEnumerable<FieldSelectionError> errors)
        : base("The saved selection could not be restored.")
        => Errors = Array.AsReadOnly(errors.OrderBy(e => e.SelectionIndex).ToArray());

    /// <summary>復元できなかった各選択の最初の問題を保存順に返します。</summary>
    public IReadOnlyList<FieldSelectionError> Errors { get; }
}
