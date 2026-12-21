using System.Drawing.Imaging;
using Immutive.StructuralView.Editing;
using Immutive.StructuralView.WinForms;

internal static class WinFormsDemo
{
    internal static void Run(string? capture = null)
    {
        // <snippet winformsBind>
        var cart = new Cart(true, [new(1, "Pen", 3), new(2, "Paper", 5)]);
        var session = Cart.StructureSchema.BeginEdit(cart);
        var items = Cart.StructureFields.Items.Source;
        using var editor = StructureEditor.Create(session);
        using var grid = StructureGrid.Create(session, items);
        // </snippet>

        // <snippet winformsPanel>
        using var window = new Form { Text = "Cart", ClientSize = new Size(640, 440) };
        editor.Dock = DockStyle.Fill;
        grid.Dock = DockStyle.Bottom;
        grid.Height = 100;
        window.Controls.Add(editor);
        window.Controls.Add(grid);
        // </snippet>

        // <snippet winformsMenu>
        grid.ContextMenuStrip!.Items.Add("Reset cart", null, (_, _) => session.Revert());
        // </snippet>

        if (capture == null)
        {
            Application.Run(window);
            return;
        }

        window.Show();
        var panel = (FlowLayoutPanel)editor.Controls[0];
        var inputs = panel.Controls.OfType<FlowLayoutPanel>()
            .SelectMany(row => row.Controls.OfType<TextBox>())
            .Where(box => box.AccessibleName == "Quantity").ToArray();
        inputs[0].Text = "9";
        inputs[1].Text = "0";
        grid.ClearSelection();
        window.Refresh();
        int column = grid.Columns.Cast<DataGridViewColumn>().Single(c => c.HeaderText == "Quantity").Index;
        var issue = session.Problems.Single();
        if (!Equals(grid[column, 0].Value, "9") || !Equals(grid[column, 1].Value, "0")
            || issue.Code != "RangeAttribute" || !grid[column, 1].ErrorText.Contains("Enter 1 to 99."))
            throw new InvalidOperationException("Expected the grid and validation feedback to follow WinForms input.");

        using var bitmap = new Bitmap(window.ClientSize.Width, window.ClientSize.Height);
        // Draw each docked control into its real client rectangle, without the window chrome.
        editor.DrawToBitmap(bitmap, editor.Bounds);
        grid.DrawToBitmap(bitmap, grid.Bounds);
        bitmap.Save(capture, ImageFormat.Png);

        // <snippet winformsTheme>
        grid.DefaultCellStyle.BackColor = Color.AliceBlue;
        editor.BackColor = Color.AliceBlue;
        editor.StateColors = grid.StateColors = new EditorColors(
            Color.PaleTurquoise, Color.Khaki, Color.LightPink);
        // </snippet>
        if (grid[column, 0].InheritedStyle.BackColor != Color.AliceBlue || inputs[1].BackColor != Color.AliceBlue ||
            grid[column, 1].ErrorText.Length == 0 || inputs[0].Text != "9")
            throw new InvalidOperationException("WinForms must preserve inherited styles and draft state.");

        // <snippet winformsView>
        var rows = session.RowView(f => f.Items,
            orderBy: row => row.Quantity.Value, descending: true,
            filter: row => row.Quantity.Value > 0,
            group: row => row.Quantity.Value > 5 ? "Bulk" : "Standard");
        using var filtered = StructureGrid.CreateView(session, items, [], rows);
        // </snippet>
        if (filtered.RowCount != 1 || filtered.TryReveal(issue) || !grid.TryReveal(issue))
            throw new InvalidOperationException("Expected the error only in the complete WinForms grid.");
        grid.ClearSelection();
        grid[column, 0].Selected = true;
        if (grid.CopySelection() != "9" || grid.PasteSelection("6\r\n4") != PasteResult.Applied
            || inputs[0].Text != "6" || inputs[1].Text != "4" || grid.TryReveal(issue)
            || filtered.RowCount != 2 || cart.Items[0].Quantity != 3)
            throw new InvalidOperationException("Expected a single paste to repair both WinForms quantities.");
    }
}
