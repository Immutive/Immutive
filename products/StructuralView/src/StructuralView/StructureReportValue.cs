using System.Globalization;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

/// <summary>基本値、代替文字列、取得不可、入力に明示されたエラーのいずれかを表します。</summary>
/// <typeparam name="T">通常の値の型です。値としてnullを許す場合はnull許容型を使います。</typeparam>
/// <remarks>状態コードは翻訳前の値で比較します。取得処理の例外をエラー状態へ自動変換しません。</remarks>
public abstract record StructureReportValue<T> : IFormattable
{
    private StructureReportValue() { }

    /// <summary>通常の値です。Dataがnullでもこの状態を維持します。</summary>
    /// <param name="Data">通常の値。</param>
    public sealed record Value(T Data) : StructureReportValue<T>
    {
        internal override string Display(CultureInfo culture) => E.DisplayFormatting.Format(Data, culture);
    }

    /// <summary>そのまま表示する代替文字列です。</summary>
    public sealed record Text : StructureReportValue<T>
    {
        /// <summary>null以外の代替文字列を指定します。</summary>
        public Text(string data) => Data = data ?? throw new ArgumentNullException(nameof(data));
        /// <summary>翻訳しない文字列です。</summary>
        public string Data { get; }
        internal override string Display(CultureInfo culture) => Data;
    }

    /// <summary>取得不可、対象外などを表します。</summary>
    public sealed record Unavailable : StructureReportValue<T>
    {
        /// <summary>表示言語に依存しない理由コードを指定します。</summary>
        public Unavailable(string code)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(code);
            Code = code;
        }
        /// <summary>比較に使用する理由コードです。</summary>
        public string Code { get; }
        internal override string Display(CultureInfo culture) => Code;
    }

    /// <summary>入力に明示されたエラーを表します。</summary>
    public sealed record Error : StructureReportValue<T>
    {
        /// <summary>表示言語に依存しないエラーコードと任意の詳細を指定します。</summary>
        public Error(string code, string? detail = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(code);
            Code = code;
            Detail = detail;
        }
        /// <summary>比較に使用するエラーコードです。</summary>
        public string Code { get; }
        /// <summary>比較対象の詳細です。既定表示ではコードだけを出します。</summary>
        public string? Detail { get; }
        internal override string Display(CultureInfo culture) => Code;
    }

    /// <summary>現在のカルチャで通常の値、代替文字列または状態コードを表示します。</summary>
    public sealed override string ToString() => Display(CultureInfo.CurrentCulture);

    /// <summary>通常の値にだけ書式を適用します。その他の状態は既定の文字列を返します。</summary>
    public string ToString(string? format, IFormatProvider? formatProvider)
        => format is not null && this is Value { Data: IFormattable value }
            ? value.ToString(format, formatProvider)
            : Display(formatProvider as CultureInfo ?? CultureInfo.CurrentCulture);

    internal abstract string Display(CultureInfo culture);
}
