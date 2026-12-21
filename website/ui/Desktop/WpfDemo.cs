using System.IO;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Immutive.StructuralView.Editing;
using Immutive.StructuralView.Wpf;
using W = System.Windows.Controls;

internal static class WpfDemo
{
    internal static void Run(string? capture = null)
    {
        // <snippet wpfBind>
        var cart = new Cart(true, [new(1, "Pen", 3), new(2, "Paper", 5)]);
        var session = Cart.StructureSchema.BeginEdit(cart);
        var items = Cart.StructureFields.Items.Source;
        using var editor = StructureEditor.Create(session);
        using var grid = StructureGrid.Create(session, items);
        // </snippet>

        // <snippet wpfPanel>
        var panel = new W.DockPanel { Background = System.Windows.Media.Brushes.White };
        grid.Height = 100;
        W.DockPanel.SetDock(grid, W.Dock.Bottom);
        panel.Children.Add(grid);
        panel.Children.Add(editor);
        // </snippet>

        // <snippet wpfMenu>
        var reset = new W.MenuItem { Header = "Reset cart" };
        reset.Click += (_, _) => session.Revert();
        grid.ContextMenu!.Items.Add(reset);
        // </snippet>

        var window = new System.Windows.Window
        {
            Title = "Cart", Content = panel, Width = 640, Height = 470
        };
        if (capture == null)
        {
            window.ShowDialog();
            return;
        }

        window.Show();
        try
        {
            void Layout()
            {
                window.UpdateLayout();
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }

            Layout();
            var stack = (W.StackPanel)((W.ScrollViewer)editor.Content).Content;
            var inputs = stack.Children.OfType<W.StackPanel>()
                .SelectMany(row => row.Children.OfType<W.TextBox>())
                .Where(box => AutomationProperties.GetName(box) == "Quantity").ToArray();
            inputs[0].Text = "9";
            inputs[1].Text = "0";
            Layout();
            var column = grid.Columns.Single(c => Equals(c.Header, "Quantity"));
            string? Text(int index) => (column.GetCellContent(grid.Items[index]) as W.TextBlock)?.Text;
            var issue = session.Problems.Single();
            if (Text(0) != "9" || Text(1) != "0" || issue.Code != "RangeAttribute"
                || !AutomationProperties.GetHelpText(inputs[1]).Contains("Enter 1 to 99."))
                throw new InvalidOperationException("Expected the grid and validation feedback to follow WPF input.");

            var bitmap = new RenderTargetBitmap((int)panel.ActualWidth, (int)panel.ActualHeight,
                96, 96, PixelFormats.Pbgra32);
            bitmap.Render(panel);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(capture);
            encoder.Save(stream);

            // <snippet wpfTheme>
            panel.Resources["StructuralView.ChangedBackground"] = System.Windows.Media.Brushes.PaleTurquoise;
            panel.Resources["StructuralView.WarningBackground"] = System.Windows.Media.Brushes.Khaki;
            panel.Resources["StructuralView.ErrorBackground"] = System.Windows.Media.Brushes.LightPink;
            // </snippet>
            Layout();
            if (!System.Windows.SystemParameters.HighContrast &&
                (column.GetCellContent(grid.Items[0])?.Parent is not W.DataGridCell changed ||
                 changed.Background is not SolidColorBrush change || change.Color != Colors.PaleTurquoise ||
                 column.GetCellContent(grid.Items[1])?.Parent is not W.DataGridCell invalid ||
                 invalid.Background is not SolidColorBrush error || error.Color != Colors.LightPink))
                throw new InvalidOperationException("Changing the host resources must update existing WPF cells.");

            // <snippet wpfView>
            var rows = session.RowView(f => f.Items,
                orderBy: row => row.Quantity.Value, descending: true,
                filter: row => row.Quantity.Value > 0,
                group: row => row.Quantity.Value > 5 ? "Bulk" : "Standard");
            using var filtered = StructureGrid.CreateView(session, items, [], rows);
            // </snippet>
            if (filtered.Items.Count != 1 || filtered.TryReveal(issue) || !grid.TryReveal(issue))
                throw new InvalidOperationException("Expected the error only in the complete WPF grid.");
            grid.SelectedCells.Clear();
            grid.SelectedCells.Add(new W.DataGridCellInfo(grid.Items[0], column));
            if (grid.CopySelection() != "9" || grid.PasteSelection("6\r\n4") != PasteResult.Applied
                || inputs[0].Text != "6" || inputs[1].Text != "4" || grid.TryReveal(issue)
                || filtered.Items.Count != 2 || cart.Items[0].Quantity != 3)
                throw new InvalidOperationException("Expected a single paste to repair both WPF quantities.");
        }
        finally { window.Close(); }
    }
}
