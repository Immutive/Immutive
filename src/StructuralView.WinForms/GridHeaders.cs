using System.Windows.Forms;

namespace Immutive.StructuralView.WinForms;

public sealed partial class StructureGrid
{
    private void EnableHeaders()
    {
        AllowUserToOrderColumns = true;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        ColumnDisplayIndexChanged += (_, _) => PlaceTable();
    }

    private bool CanArrange => AllowUserToOrderColumns;
    private bool MayMove(int from, int to) => Columns[from].Frozen == Columns[to].Frozen;
    private bool CanSort(int index) => Columns[index].SortMode == DataGridViewColumnSortMode.Programmatic;
    private bool ColumnVisible(int index) => Columns[index].Visible;
    private void SetVisible(int index, bool visible) => Columns[index].Visible = visible;
    private readonly record struct ColumnSettings(int Width, float Weight, bool Visible, DataGridViewCellStyle? Style);

    private ColumnSettings SettingsFor(int i)
    {
        var column = Columns[i];
        return new(column.Width, column.FillWeight, column.Visible,
            column.HasDefaultCellStyle ? new DataGridViewCellStyle(column.DefaultCellStyle) : null);
    }

    private void ApplySettings(int index, ColumnSettings value)
    {
        var column = Columns[index];
        if (column.InheritedAutoSizeMode == DataGridViewAutoSizeColumnMode.Fill) column.FillWeight = value.Weight;
        else column.Width = value.Width;
        if (value.Style != null) column.DefaultCellStyle = value.Style;
        SetVisible(index, value.Visible);
    }

    private void SelectCells((int Row, int Col)? current, List<(int Row, int Col)> selected)
    {
        CurrentCell = current is { } pos ? Rows[pos.Row].Cells[pos.Col] : null;
        ClearSelection();
        foreach (var cell in selected) Rows[cell.Row].Cells[cell.Col].Selected = true;
    }

    private void RefreshHeaders()
    {
        for (int i = 0; i < displayed.Length; i++)
        {
            string heading = Heading(i, Columns[i].HeaderText);
            if (Columns[i].HeaderText != heading) Columns[i].HeaderText = heading;
        }
    }

    /// <inheritdoc/>
    protected override void OnColumnHeaderMouseClick(DataGridViewCellMouseEventArgs e)
    {
        base.OnColumnHeaderMouseClick(e);
        if (e.Button == MouseButtons.Left) CycleSort(e.ColumnIndex, ModifierKeys.HasFlag(Keys.Shift));
    }

    /// <inheritdoc/>
    protected override void OnRowHeaderMouseClick(DataGridViewCellMouseEventArgs e)
    {
        base.OnRowHeaderMouseClick(e);
        if (e.Button == MouseButtons.Left) ToggleRow(e.RowIndex);
    }

    private readonly List<ContextMenuStrip> headerMenus = [];

    private void ClearHeaderMenus()
    {
        foreach (var menu in headerMenus) menu.Dispose();
        headerMenus.Clear();
    }

    private void InstallHeaderMenus()
    {
        foreach (DataGridViewColumn column in Columns)
        {
            if (!displayed[column.Index].Table && !displayed[column.Index].Summary)
                column.SortMode = DataGridViewColumnSortMode.Programmatic;
            var menu = new ContextMenuStrip();
            headerMenus.Add(menu);
            column.HeaderCell.ContextMenuStrip = menu;
            menu.Opening += (_, e) =>
            {
                var old = menu.Items.Cast<ToolStripItem>().ToArray();
                menu.Items.Clear();
                foreach (var item in old) item.Dispose();
                Populate(menu, column.Index);
                e.Cancel = menu.Items.Count == 0;
            };
        }
    }

    private static void AddCommand(ContextMenuStrip menu, string name, string label, Action run) =>
        menu.Items.Add(new ToolStripMenuItem(label, null, (_, _) => run()) { Name = name });

    private void AddFilter(ContextMenuStrip menu, string label, string previous, Func<string, bool> apply)
    {
        var input = new ToolStripTextBox
        {
            Name = "Filter", Text = previous, AccessibleName = label, ToolTipText = ui.FilterHelp
        };
        menu.Items.Add(input);
        void Submit()
        {
            if (apply(input.Text)) menu.Close();
            else
            {
                input.AccessibleDescription = input.ToolTipText = ui.InvalidFilter;
                input.SelectAll();
                System.Media.SystemSounds.Beep.Play();
            }
        }
        input.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Submit();
        };
        AddCommand(menu, "ApplyFilter", ui.Apply + " · " + label, Submit);
    }
}
