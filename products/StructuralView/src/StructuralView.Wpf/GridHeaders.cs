using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Immutive.StructuralView.Wpf;

public sealed partial class StructureGrid
{
    private void EnableHeaders() => CanUserReorderColumns = CanUserSortColumns = true;
    private bool HostEnabled => IsEnabled;
    private bool CanArrange => CanUserReorderColumns;
    private bool MayMove(int from, int to) =>
        Columns[from].CanUserReorder && Columns[to].CanUserReorder && Columns[from].IsFrozen == Columns[to].IsFrozen;
    private bool CanSort(int index) => CanUserSortColumns && Columns[index].CanUserSort;
    private bool ColumnVisible(int index) => Columns[index].Visibility == Visibility.Visible;
    private void SetVisible(int index, bool visible) => Columns[index].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    private readonly record struct ColumnSettings(DataGridLength Width, Visibility Visibility);

    private ColumnSettings SettingsFor(int i) => new(Columns[i].Width, Columns[i].Visibility);

    private void ApplySettings(int index, ColumnSettings value)
    {
        Columns[index].Width = value.Width;
        Columns[index].Visibility = value.Visibility;
    }

    private void SelectCells((int Row, int Col)? current, List<(int Row, int Col)> selected)
    {
        if (current is { } pos) CurrentCell = new DataGridCellInfo(Items[pos.Row], Columns[pos.Col]);
        else CurrentItem = null;
        SelectedCells.Clear();
        foreach (var cell in selected) SelectedCells.Add(new DataGridCellInfo(Items[cell.Row], Columns[cell.Col]));
    }

    private void RefreshHeaders()
    {
        for (int i = 0; i < displayed.Length; i++)
        {
            if (Columns[i].Header is not string current) continue;
            string heading = Heading(i, current);
            if (!Equals(Columns[i].Header, heading)) Columns[i].Header = heading;
        }
    }

    /// <inheritdoc/>
    protected override void OnSorting(DataGridSortingEventArgs e)
    {
        // The built-in collection sort would detach native positions from draft cells.
        // 標準ソートでは表示位置と下書きがずれるため、同じ行ビューだけを並べ替える。
        e.Handled = true;
        CycleSort(Columns.IndexOf(e.Column), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }

    private T? Ancestor<T>(DependencyObject start) where T : Visual
    {
        for (var node = start as Visual; node != null && node != this; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (node is T match) return match;
            if (node is StructureGrid) break;
        }
        return null;
    }

    /// <inheritdoc/>
    protected override void OnContextMenuOpening(ContextMenuEventArgs e)
    {
        base.OnContextMenuOpening(e);
        if (e.Handled || !Ready || e.OriginalSource is not DependencyObject source ||
            Ancestor<DataGridColumnHeader>(source) is not { Column: { } column } header ||
            Columns.IndexOf(column) is not (>= 0 and var index)) return;
        e.Handled = true;
        OpenHeaderMenu(index, header);
    }

    private void OpenHeaderMenu(int column, UIElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Bottom };
        Populate(menu, column);
        menu.IsOpen = true;
    }

    private static void AddCommand(ContextMenu menu, string name, string label, Action run)
    {
        var item = new MenuItem { Header = label, Name = name };
        item.Click += (_, _) => run();
        menu.Items.Add(item);
    }

    private void AddFilter(ContextMenu menu, string label, string previous, Func<string, bool> apply)
    {
        var input = new TextBox { Name = "Filter", Text = previous, MinWidth = 140, ToolTip = ui.FilterHelp };
        AutomationProperties.SetName(input, label);
        var error = new TextBlock { Text = ui.InvalidFilter, Visibility = Visibility.Collapsed };
        var panel = new StackPanel { Children = { input, error } };
        menu.Items.Add(new MenuItem { Header = panel, StaysOpenOnClick = true });
        input.TextChanged += (_, _) =>
        {
            error.Visibility = Visibility.Collapsed;
            input.ClearValue(AutomationProperties.HelpTextProperty);
            input.ToolTip = ui.FilterHelp;
        };
        void Submit()
        {
            if (apply(input.Text)) menu.IsOpen = false;
            else
            {
                input.ToolTip = ui.InvalidFilter;
                AutomationProperties.SetHelpText(input, ui.InvalidFilter);
                error.Visibility = Visibility.Visible;
                input.Focus();
                input.SelectAll();
            }
        }
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Submit();
        };
        var applyItem = new MenuItem { Header = ui.Apply + " · " + label, Name = "ApplyFilter", StaysOpenOnClick = true };
        applyItem.Click += (_, _) => Submit();
        menu.Items.Add(applyItem);
    }
}
