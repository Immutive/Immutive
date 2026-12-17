using System.Globalization;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

// 表示に使った設定のうち、出力時に必要なものだけを残す。名前や値の取得関数は呼び直さない。
internal sealed class DisplayOutput
{
    private readonly StructureDisplayNode? root;
    private readonly E.ProjectionRules? columns;
    private Dictionary<E.ProjectedNode, StructureDisplayNode>? items;
    internal E.PresentationContext Context { get; }
    internal StructureLayout? Layout { get; }
    internal E.RenderedSide Side { get; }

    internal DisplayOutput(StructureDisplayNode? root,
        E.PresentationContext context, E.RenderConfiguration configuration, E.RenderLabelSet labels,
        E.PathFormatConfiguration format)
    {
        this.root = root;
        Context = context;
        Layout = configuration.Layout;
        columns = configuration.ColumnRules;
        Side = new(labels, format, Lookup);
    }

    internal E.RenderConfiguration Configuration(StructureLayout? layout) =>
        new() { Layout = layout, ColumnRules = columns };

    private (string Name, E.RenderCell Cell) Lookup(E.ProjectedNode key)
    {
        var node = (Volatile.Read(ref items) ?? LazyInitializer.EnsureInitialized(ref items, Index))[key];
        return (node.Name, node.Cell);
    }

    private Dictionary<E.ProjectedNode, StructureDisplayNode> Index()
        => StructureDisplayNode.Walk(root, valuesOnly: false).ToDictionary(node => node.Inner);
}

public readonly partial struct StructureDisplayTree
{
    /// <summary>表示した名前と値を使って Markdown として返します。改行は LF です。</summary>
    public string RenderMarkdown(StructureLayout? layout = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        WriteMarkdown(writer, layout);
        return writer.ToString();
    }

    /// <summary>表示した名前と値を使って Markdown として書き込みます。出力先の改行設定を使い、閉じません。</summary>
    public void WriteMarkdown(TextWriter writer, StructureLayout? layout = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Write(new E.MarkdownReportWriter(writer), layout);
    }

    /// <summary>表示した名前と値を使って HTML 断片として返します。改行は LF です。</summary>
    public string RenderHtml(StructureLayout? layout = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        WriteHtml(writer, layout);
        return writer.ToString();
    }

    /// <summary>表示した名前と値を使って HTML 断片として書き込みます。出力先の改行設定を使い、閉じません。</summary>
    public void WriteHtml(TextWriter writer, StructureLayout? layout = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Write(new E.HtmlReportWriter(writer), layout);
    }

    /// <summary>表示した名前と値を使って JSON の表示レポートとして返します。</summary>
    public string RenderJson(StructureLayout? layout = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        WriteJson(writer, layout);
        return writer.ToString();
    }

    /// <summary>表示した名前と値を使って JSON の表示レポートとして書き込みます。出力先は閉じません。</summary>
    public void WriteJson(TextWriter writer, StructureLayout? layout = null)
    {
        var report = new E.JsonReportWriter(writer);
        Write(report, layout);
        report.Complete();
    }

    /// <summary>表示した名前と値を使って XML の表示レポートとして返します。</summary>
    public string RenderXml(StructureLayout? layout = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        WriteXml(writer, layout);
        return writer.ToString();
    }

    /// <summary>表示した名前と値を使って XML の表示レポートとして書き込みます。出力先は閉じません。</summary>
    public void WriteXml(TextWriter writer, StructureLayout? layout = null)
    {
        using var report = new E.XmlReportWriter(writer);
        Write(report, layout);
    }

    private void Write(E.ReportWriter writer, StructureLayout? layout)
    {
        if (Root is null) return;
        var output = Output!;
        E.TableRenderer.Write(Root.Inner, writer, output.Context, output.Configuration(layout ?? output.Layout), output.Side);
    }
}

public sealed partial class StructureDisplayComparison
{
    /// <summary>表示した名前と値を使って Markdown として返します。改行は LF です。</summary>
    public string RenderMarkdown(StructureLayout? layout = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        WriteMarkdown(writer, layout);
        return writer.ToString();
    }

    /// <summary>表示した名前と値を使って Markdown として書き込みます。出力先の改行設定を使い、閉じません。</summary>
    public void WriteMarkdown(TextWriter writer, StructureLayout? layout = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Write(new E.MarkdownReportWriter(writer), layout);
    }

    /// <summary>表示した名前と値を使って HTML 断片として返します。改行は LF です。</summary>
    public string RenderHtml(StructureLayout? layout = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        WriteHtml(writer, layout);
        return writer.ToString();
    }

    /// <summary>表示した名前と値を使って HTML 断片として書き込みます。出力先の改行設定を使い、閉じません。</summary>
    public void WriteHtml(TextWriter writer, StructureLayout? layout = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Write(new E.HtmlReportWriter(writer), layout);
    }

    /// <summary>表示した名前と値を使って JSON の表示レポートとして返します。</summary>
    public string RenderJson(StructureLayout? layout = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        WriteJson(writer, layout);
        return writer.ToString();
    }

    /// <summary>表示した名前と値を使って JSON の表示レポートとして書き込みます。出力先は閉じません。</summary>
    public void WriteJson(TextWriter writer, StructureLayout? layout = null)
    {
        var report = new E.JsonReportWriter(writer);
        Write(report, layout);
        report.Complete();
    }

    /// <summary>表示した名前と値を使って XML の表示レポートとして返します。</summary>
    public string RenderXml(StructureLayout? layout = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        WriteXml(writer, layout);
        return writer.ToString();
    }

    /// <summary>表示した名前と値を使って XML の表示レポートとして書き込みます。出力先は閉じません。</summary>
    public void WriteXml(TextWriter writer, StructureLayout? layout = null)
    {
        using var report = new E.XmlReportWriter(writer);
        Write(report, layout);
    }

    private void Write(E.ReportWriter writer, StructureLayout? layout)
    {
        var left = Before.Output!;
        var right = After.Output!;
        layout ??= right.Layout;
        var output = layout?.ComparisonOrder == StructureComparisonOrder.Before ? left : right;
        // 表示の片側だけを保持する場合には、もう片側の索引を引き継がない。
        (string Name, E.RenderCell Cell) Lookup(E.ProjectedNode key)
        {
            var item = visible[key];
            return (item.Result!.Name, item.Cell);
        }
        string? CounterpartName(E.ProjectedNode node) => visible[node].Counterpart?.Name;
        E.RenderedSide Bind(DisplayOutput side) => side.Side with { Lookup = Lookup, CounterpartName = CounterpartName };
        E.TableRenderer.Write(comparison, writer, output.Context, output.Configuration(layout), Bind(left), Bind(right));
    }
}
