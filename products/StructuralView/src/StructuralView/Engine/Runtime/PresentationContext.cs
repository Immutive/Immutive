using System.Globalization;

namespace Immutive.StructuralView.Engine;

/// <summary>表示操作で使う数値・日時のカルチャとUIリソースのカルチャ。</summary>
internal sealed record PresentationContext
{
    /// <summary>数値・日時などの読み取り専用カルチャ。</summary>
    public CultureInfo Culture { get; }
    /// <summary>表示リソース用の読み取り専用カルチャ。</summary>
    public CultureInfo UICulture { get; }

    /// <summary>表示カルチャとリソースカルチャを指定します。</summary>
    /// <param name="culture">書式カルチャ。</param>
    /// <param name="uiCulture">リソースカルチャ。</param>
    public PresentationContext(CultureInfo culture,CultureInfo uiCulture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        ArgumentNullException.ThrowIfNull(uiCulture);
        Culture=CultureInfo.ReadOnly(culture);
        UICulture=CultureInfo.ReadOnly(uiCulture);
    }

    /// <summary>呼び出し時の現在カルチャとUIカルチャから表示コンテキストを取得します。</summary>
    public static PresentationContext Current => new(CultureInfo.CurrentCulture,CultureInfo.CurrentUICulture);
    /// <summary>両方のカルチャを同一指定したコンテキストを作成します。</summary>
    /// <param name="culture">書式およびリソース用カルチャ。</param>
    public static PresentationContext ForCulture(CultureInfo culture)=>new(culture,culture);
}
