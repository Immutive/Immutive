using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Xml;

namespace Immutive.StructuralView.Engine;

internal abstract class StructuredReportWriter : ReportWriter
{
    internal override string Escape(string text) => text;
    internal override string State(string label) => label;
    internal override string Indent(string name, int levels) => new string('\u00a0', levels * 2) + name;
}

internal sealed class JsonReportWriter : StructuredReportWriter
{
    private static readonly JavaScriptEncoder Encoder = JavaScriptEncoder.Create(UnicodeRanges.All);
    private readonly TextWriter writer;
    private bool hasBlocks;
    private bool table;
    private bool hasRows;

    internal JsonReportWriter(TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        this.writer = writer;
        writer.Write("{\"blocks\":[");
    }

    private void StartBlock(string type)
    {
        if (hasBlocks) writer.Write(',');
        hasBlocks = true;
        writer.Write("{\"type\":\"");
        writer.Write(type);
        writer.Write('"');
    }

    private void StringValue(string text)
    {
        writer.Write('"');
        Encoder.Encode(writer, text);
        writer.Write('"');
    }

    internal override void Header(params string[] labels)
    {
        StartBlock("table");
        writer.Write(",\"columns\":[");
        for (int i = 0; i < labels.Length; i++)
        {
            if (i != 0) writer.Write(',');
            StringValue(labels[i]);
        }
        writer.Write("],\"rows\":[");
        table = true;
        hasRows = false;
    }

    internal override void Row(string name, params ReadOnlySpan<string> values)
    {
        if (hasRows) writer.Write(',');
        hasRows = true;
        writer.Write('[');
        StringValue(name);
        foreach (var value in values)
        {
            writer.Write(',');
            StringValue(value);
        }
        writer.Write(']');
    }

    internal override void ListItem(int depth, string name, string value)
    {
        StartBlock("item");
        writer.Write(",\"depth\":");
        writer.Write(depth.ToString(CultureInfo.InvariantCulture));
        writer.Write(",\"name\":");
        StringValue(name);
        writer.Write(",\"value\":");
        StringValue(value);
        writer.Write('}');
    }

    internal override void Heading(string text) => TextBlock("heading", text);
    internal override void Note(string text) => TextBlock("note", text);

    private void TextBlock(string type, string text)
    {
        StartBlock(type);
        writer.Write(",\"text\":");
        StringValue(text);
        writer.Write('}');
    }

    internal override void End()
    {
        if (table) writer.Write("]}");
        table = false;
    }

    internal void Complete() => writer.Write("]}");
}

internal sealed class XmlReportWriter : StructuredReportWriter, IDisposable
{
    private readonly XmlWriter xml;
    private bool table;

    internal XmlReportWriter(TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        xml = XmlWriter.Create(writer, new XmlWriterSettings
        {
            OmitXmlDeclaration = true,
            NewLineHandling = NewLineHandling.Entitize,
            CloseOutput = false
        });
        xml.WriteStartElement("report");
    }

    internal override void Header(params string[] labels)
    {
        xml.WriteStartElement("table");
        xml.WriteStartElement("columns");
        foreach (var label in labels) Element("column", label);
        xml.WriteEndElement();
        table = true;
    }

    internal override void Row(string name, params ReadOnlySpan<string> values)
    {
        xml.WriteStartElement("row");
        Element("cell", name);
        foreach (var value in values) Element("cell", value);
        xml.WriteEndElement();
    }

    internal override void ListItem(int depth, string name, string value)
    {
        xml.WriteStartElement("item");
        xml.WriteAttributeString("depth", XmlConvert.ToString(depth));
        Element("name", name);
        Element("value", value);
        xml.WriteEndElement();
    }

    internal override void Heading(string text) => Element("heading", text);
    internal override void Note(string text) => Element("note", text);

    private void Element(string name, string text)
    {
        // XML 1.0 forbids some code points even in numeric character references.
        char[]? clean = null;
        for (int i = 0; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i])) continue;
            if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i]))
            {
                i++;
                continue;
            }
            (clean ??= text.ToCharArray())[i] = '\ufffd';
        }
        // Preserve whitespace-only fields for XML readers that otherwise discard them.
        // 空白だけの項目が XML の読み込み時に取り除かれないようにする。
        if (text.Length > 0 && text.AsSpan().IndexOfAnyExcept(" \t\r\n") < 0)
        {
            xml.WriteStartElement(name);
            xml.WriteAttributeString("xml", "space", null, "preserve");
            xml.WriteString(text);
            xml.WriteEndElement();
        }
        else xml.WriteElementString(name, clean is null ? text : new string(clean));
    }

    internal override void End()
    {
        if (table) xml.WriteEndElement();
        table = false;
    }

    public void Dispose() => xml.Dispose();
}
