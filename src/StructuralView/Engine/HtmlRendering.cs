namespace Immutive.StructuralView.Engine;

/// <summary>単一の構造と比較結果をHTML断片として出力します。</summary>
internal static class HtmlRendering
{
    /// <summary>投影済みの構造をHTML断片で書き出します。書き込み先の所有権と改行設定は呼び出し元にあります。</summary>
    public static void WriteHtml(this ProjectedNode source, TextWriter writer,
        PresentationContext context, RenderConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(writer);
        TableRenderer.Write(source, new HtmlReportWriter(writer), context, configuration);
    }

    /// <summary>投影済みの比較結果をHTML断片で書き出します。書き込み先の所有権と改行設定は呼び出し元にあります。</summary>
    public static void WriteHtml(this ProjectedComparison source, TextWriter writer,
        PresentationContext context, RenderConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(writer);
        TableRenderer.Write(source, new HtmlReportWriter(writer), context, configuration);
    }

    /// <summary>構造の既定投影をLF改行のHTML断片として返します。カルチャ省略時は呼び出し時の設定を使います。</summary>
    public static string RenderHtml(this StructureNode source,
        PresentationContext? context = null, RenderConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        context ??= PresentationContext.Current;
        using var writer = new StringWriter(context.Culture) { NewLine = "\n" };
        TableRenderer.Write(source.Project(), new HtmlReportWriter(writer), context, configuration);
        return writer.ToString();
    }

    /// <summary>差分のみの既定投影をLF改行のHTML断片として返します。カルチャ省略時は呼び出し時の設定を使います。</summary>
    public static string RenderHtml(this Comparison source,
        PresentationContext? context = null, RenderConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        context ??= PresentationContext.Current;
        using var writer = new StringWriter(context.Culture) { NewLine = "\n" };
        TableRenderer.Write(source.Project(), new HtmlReportWriter(writer), context, configuration);
        return writer.ToString();
    }

    /// <summary>投影済みの構造をLF改行のHTML断片として返します。カルチャ省略時は呼び出し時の設定を使います。</summary>
    public static string RenderHtml(this ProjectedNode source,
        PresentationContext? context = null, RenderConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        context ??= PresentationContext.Current;
        using var writer = new StringWriter(context.Culture) { NewLine = "\n" };
        TableRenderer.Write(source, new HtmlReportWriter(writer), context, configuration);
        return writer.ToString();
    }

    /// <summary>投影済みの比較結果をLF改行のHTML断片として返します。カルチャ省略時は呼び出し時の設定を使います。</summary>
    public static string RenderHtml(this ProjectedComparison source,
        PresentationContext? context = null, RenderConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        context ??= PresentationContext.Current;
        using var writer = new StringWriter(context.Culture) { NewLine = "\n" };
        TableRenderer.Write(source, new HtmlReportWriter(writer), context, configuration);
        return writer.ToString();
    }
}
