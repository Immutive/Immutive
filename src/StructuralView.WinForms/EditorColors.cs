using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Immutive.StructuralView.WinForms;

/// <summary>State backgrounds for grid cells and form labels. Use Color.Empty to keep the inherited background.</summary>
/// <param name="Changed">Background for an edited field without a diagnostic.</param>
/// <param name="Warning">Background for a warning without an error.</param>
/// <param name="Error">Background for invalid input or a validation error.</param>
public readonly record struct EditorColors(Color Changed, Color Warning, Color Error)
{
    internal static EditorColors Default => new(Color.LemonChiffon, Color.PeachPuff, Color.MistyRose);

    internal Color Background(StructureEditor.Entry item)
    {
        var color = item.Error != null ? Error : item.Warning != null ? Warning :
            item.Original != null ? Changed : Color.Empty;
        return !color.IsEmpty && SystemInformation.HighContrast ? Color.Empty : color;
    }
}

public sealed partial class StructureEditor
{
    private EditorColors colors = EditorColors.Default;

    /// <summary>Set the backgrounds of changed, warning and error labels without rebuilding the form.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public EditorColors StateColors
    {
        get => colors;
        set
        {
            if (colors == value) return;
            colors = value;
            RefreshColors();
        }
    }
}

public sealed partial class StructureGrid
{
    private EditorColors colors = EditorColors.Default;

    /// <summary>Set state backgrounds for this grid, its child grids and its detail forms. Selection uses the native style.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public EditorColors StateColors
    {
        get => colors;
        set
        {
            if (colors == value) return;
            colors = value;
            if (child != null) child.StateColors = value;
            if (editor != null) editor.StateColors = value;
            Invalidate();
        }
    }

    // CellFormatting gets a transient inherited style. Never materialize a style on each cell.
    // 継承後の表示用スタイルだけに状態を重ねる。セルごとのスタイルを作らない。
    /// <inheritdoc/>
    protected override void OnCellFormatting(DataGridViewCellFormattingEventArgs e)
    {
        if (At(e.RowIndex, e.ColumnIndex) is { } entry && e.CellStyle is { } style)
        {
            var background = colors.Background(entry);
            if (!background.IsEmpty) style.BackColor = background;
            if (!entry.Access.Focusable) style.ForeColor = SystemColors.GrayText;
        }
        base.OnCellFormatting(e);
    }

    private void ApplyMenuTheme(ContextMenuStrip menu)
    {
        menu.Font = Font;
        menu.BackColor = DefaultCellStyle.BackColor;
        menu.ForeColor = DefaultCellStyle.ForeColor;
    }

    private void ApplyHost()
    {
        if (defaultMenu != null) ApplyMenuTheme(defaultMenu);
        if (detailWindow != null)
        {
            detailWindow.Font = Font;
            detailWindow.BackColor = DefaultCellStyle.BackColor;
            detailWindow.ForeColor = DefaultCellStyle.ForeColor;
        }
        if (child != null)
        {
            child.DefaultCellStyle = new DataGridViewCellStyle(DefaultCellStyle);
            child.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle(AlternatingRowsDefaultCellStyle);
            child.RowsDefaultCellStyle = new DataGridViewCellStyle(RowsDefaultCellStyle);
            child.BackgroundColor = BackgroundColor;
            child.GridColor = GridColor;
            child.StateColors = colors;
        }
    }
}
