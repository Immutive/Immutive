using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Immutive.StructuralView.Wpf;

public sealed partial class StructureGrid : DataGrid, IDisposable
{
    private StructureGrid()
    {
        AutoGenerateColumns = CanUserAddRows = CanUserDeleteRows = CanUserReorderColumns = CanUserSortColumns = false;
        SelectionUnit = DataGridSelectionUnit.Cell;
        ClipboardCopyMode = DataGridClipboardCopyMode.None;
        HeadersVisibility = DataGridHeadersVisibility.Column;
        ColumnWidth = new DataGridLength(1, DataGridLengthUnitType.Star);
        SetResourceReference(ImplicitCellStyleProperty, typeof(DataGridCell));
        DataObject.AddCopyingHandler(this, (_, e) =>
        {
            if (inlinePanel?.IsKeyboardFocusWithin != true && CurrentCell.IsValid &&
                At(Items.IndexOf(CurrentItem), Columns.IndexOf(CurrentColumn))?.Cell?.Access.CanCopy != true)
                e.CancelCommand();
        });
    }

    /// <summary>Detach this view from its session.</summary>
    public void Dispose()
    {
        DetachGrid();
        IsEnabled = false;
        ItemsSource = null;
    }

    private void InstallMenu()
    {
        var menu = new ContextMenu();
        MenuItem Add(string id, string label, string shortcut, Action action)
        {
            var item = new MenuItem { Name = id, Header = label, InputGestureText = shortcut };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
        var copy = Add("Copy", ui.Copy, "Ctrl+C", () => Transfer(true));
        var pasteItem = Add("Paste", ui.Paste, "Ctrl+V", () => Transfer(false));
        if (containerGrid != null)
        {
            var restore = Add("Restore", ui.Restore, "", () => RestoreCurrent()?.Invoke());
            menu.Opened += (_, _) => restore.IsEnabled = RestoreCurrent() != null;
        }
        menu.Items.Add(new Separator());
        Add("SelectAll", ui.SelectAll, "Ctrl+A", SelectAllCells);
        if (rowView != null) Add("ClearGrid", ui.ClearGrid, "", () => rowView?.Clear());
        menu.Opened += (_, _) =>
        {
            copy.IsEnabled = CopySelection() != null;
            pasteItem.IsEnabled = CanPasteHere();
        };
        ApplyMenuTheme(menu);
        ContextMenu = menu;
    }

    /// <inheritdoc/>
    protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseRightButtonDown(e);
        if (e.Handled || editing >= 0 || inlinePanel?.IsMouseOver == true) return;
        for (var node = e.OriginalSource as Visual; node != null && node != this;
             node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (node is not DataGridCell cell) continue;
            if (!cell.IsSelected)
            {
                SelectedCells.Clear();
                CurrentCell = new DataGridCellInfo(cell);
                cell.IsSelected = true;
                cell.Focus();
            }
            break;
        }
    }

    private Window? detailWindow;
    private (int, int) Position() => CurrentCell.IsValid ? (Items.IndexOf(CurrentItem), Columns.IndexOf(CurrentColumn)) : (-1, -1);
    private void ShowDetail(string title, StructureEditor control)
    {
        var window = new Window { Title = title, Width = 580, Height = 330, ShowInTaskbar = false, Content = control };
        if (Window.GetWindow(this) is { } owner) window.Owner = owner;
        ShareResources(window);
        detailWindow = window;
        window.Closed += (_, _) => { detailWindow = null; ClosedDetail(); };
        window.Show();
    }
    private void UpdateTitle(string title)
    {
        if (detailWindow != null) detailWindow.Title = title;
    }
    private void CloseDetail() => detailWindow?.Close();
    private void ReturnFocus(int row, int col)
    {
        CurrentCell = new DataGridCellInfo(Items[row], Columns[col]);
        ScrollIntoView(Items[row], Columns[col]);
        UpdateLayout();
        if (Columns[col].GetCellContent(Items[row])?.Parent is DataGridCell cell) cell.Focus();
        else Focus();
    }

    /// <inheritdoc/>
    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (Ready && e.OriginalSource is DependencyObject origin && Ancestor<System.Windows.Controls.Primitives.DataGridRowHeader>(origin) is { } header)
        {
            if (ItemsControl.ContainerFromElement(this, header) is DataGridRow owner)
                e.Handled = ToggleRow(Items.IndexOf(owner.Item));
            return;
        }
        if (inlinePanel?.IsMouseOver != true && e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(this, source) is DataGridRow row &&
            row.Item == CurrentItem && SelectedCells.Count == 1)
            Activate();
    }

    // Keep only the open table alive. Virtualized cells resolve the current content by row.
    // 開いた表だけを保持し、仮想化されたセルは現在の行から表示内容を取得する。
    private sealed class RepeatColumn(int column) : DataGridColumn
    {
        protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
        {
            var presenter = new ContentControl { Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            presenter.SetBinding(ContentControl.ContentProperty, new Binding($"[{column}].Content"));
            return presenter;
        }

        protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem) =>
            GenerateElement(cell, dataItem);
    }

    private DockPanel? inlinePanel;
    private Value? expanded;
    private DataGridColumn? expandedColumn;
    private double oldWidth;

    private void MountTable(int row, int col, StructureGrid grid)
    {
        var title = TableTitle(row, col);
        AutomationProperties.SetName(grid, title);
        grid.SetBinding(CellStyleProperty, new Binding(nameof(CellStyle)) { Source = this });
        var close = new Button { Content = $"{title} · {ui.Close}" };
        DockPanel.SetDock(close, Dock.Top);
        close.Click += (_, _) => CloseTable(true);
        inlinePanel = new DockPanel { Height = 182, Children = { close, grid } };
        expandedColumn = Columns[col];
        oldWidth = expandedColumn.MinWidth;
        expandedColumn.MinWidth = Math.Max(oldWidth, 288);
        expanded = values[row][col];
        expanded.Host(inlinePanel);
    }

    private void UnmountTable()
    {
        if (inlinePanel == null) return;
        inlinePanel.Children.Clear();
        inlinePanel = null;
        expanded!.Host(null);
        expanded = null;
        expandedColumn!.MinWidth = oldWidth;
        expandedColumn = null;
    }

    private sealed class Value : INotifyPropertyChanged
    {
        public string? Heading { get; private set; }
        public string Text { get; set; } = "";
        public string Hint { get; private set; } = "";
        public DependencyProperty? State { get; private set; }
        public bool Enabled { get; private set; }
        private DockPanel? panel;
        public object Content => panel == null ? Text : panel;
        public event PropertyChangedEventHandler? PropertyChanged;

        internal void Host(DockPanel? control)
        {
            panel = control;
            PropertyChanged?.Invoke(this, new(nameof(Content)));
        }

        internal void Update(StructureEditor.Entry? item, string? heading)
        {
            string text = item?.Text ?? "", hint = item?.Hint ?? "";
            var state = EditorAppearance.State(item);
            bool enabled = item?.Access.Focusable == true;
            if (Text == text && Hint == hint && State == state && Enabled == enabled && Heading == heading) return;
            (Text, Hint, State, Enabled, Heading) = (text, hint, state, enabled, heading);
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    private Value[][] values = [];

    private void AfterEdit(Action action) => Dispatcher.BeginInvoke(action);

    private bool rowHeadings;

    /// <inheritdoc/>
    protected override void OnLoadingRow(DataGridRowEventArgs e)
    {
        // Bind the generated header separately so the host still owns RowStyle and its template.
        // 行のスタイルとテンプレートを置き換えず、見出しだけをバインドする。
        if (rowView != null || rowHeadings || containerGrid != null)
            e.Row.SetBinding(DataGridRow.HeaderProperty, new Binding("[0].Heading"));
        base.OnLoadingRow(e);
    }

    private void DisplayRows(Field[] fields, StructureEditor.Entry?[][]? previousRows, bool columnsChanged, List<string?> headings)
    {
        bool previous = rowHeadings;
        rowHeadings = headings.Any(h => !string.IsNullOrEmpty(h));
        if (previousRows == null)
        {
            CancelEdit();
            SelectedCells.Clear();
            ItemsSource = null;
            if (columnsChanged)
            {
                Columns.Clear();
                for (int j = 0; j < fields.Length; j++)
                {
                    DataGridColumn column = fields[j].Table
                        ? new RepeatColumn(j) { IsReadOnly = true }
                        : new DataGridTextColumn
                    {
                        IsReadOnly = fields[j].Summary,
                        Binding = new Binding($"[{j}].Text") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit }
                    };
                    column.Header = fields[j].Label;
                    column.DisplayIndex = j;
                    column.CellStyle = EditorAppearance.CellStyle(j, HostCellStyle);
                    Columns.Add(column);
                }
                // Initialize the display map before a refresh can clear unrealized columns.
                // 初回描画前に列を再構築する場合も、先に表示順を確定しておく。
                if (Columns.Count != 0) _ = ColumnFromDisplayIndex(0);
            }
            values = data.Select(row => row.Select(_ => new Value()).ToArray()).ToArray();
            ItemsSource = values;
        }
        if (rowHeadings) HeadersVisibility = DataGridHeadersVisibility.All;
        else if (previous && HeadersVisibility == DataGridHeadersVisibility.All)
            HeadersVisibility = DataGridHeadersVisibility.Column;
        for (int i = 0; i < data.Length; i++)
            for (int j = 0; j < fields.Length; j++)
                values[i][j].Update(data[i][j], j == 0 ? headings[i] : null);
    }

    /// <inheritdoc/>
    protected override void OnBeginningEdit(DataGridBeginningEditEventArgs e)
    {
        base.OnBeginningEdit(e);
        if (!e.Cancel) e.Cancel = !Start(Items.IndexOf(e.Row.Item), Columns.IndexOf(e.Column));
    }

    /// <inheritdoc/>
    protected override void OnCellEditEnding(DataGridCellEditEndingEventArgs e)
    {
        base.OnCellEditEnding(e);
        if (e.Cancel) return;
        if (e.EditAction == DataGridEditAction.Commit && e.EditingElement is TextBox box)
            Finish(Items.IndexOf(e.Row.Item), Columns.IndexOf(e.Column), box.Text);
        else editing = -1;
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (inlinePanel?.IsKeyboardFocusWithin == true) return;
        if (Ready && e.SystemKey == Key.Down && Keyboard.Modifiers == ModifierKeys.Alt && HeaderTarget() is >= 0 and var index)
        {
            var cell = CurrentCell.IsValid ? Columns[index].GetCellContent(CurrentItem) : null;
            OpenHeaderMenu(index, cell ?? (UIElement)this);
            e.Handled = true;
            return;
        }
        if (editing < 0 && e.Key == Key.Escape && containerGrid != null)
        {
            e.Handled = true;
            containerGrid.CloseTable(true);
            return;
        }
        if (editing < 0 && e.Key == Key.Enter && Activate())
        {
            e.Handled = true;
            return;
        }
        if (editing < 0 && ((Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.C or Key.V or Key.Insert) ||
            (Keyboard.Modifiers == ModifierKeys.Shift && e.Key == Key.Insert)))
        {
            e.Handled = true;
            Transfer(e.Key == Key.C || (e.Key == Key.Insert && Keyboard.Modifiers == ModifierKeys.Control));
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private IEnumerable<(int Row, int Col)> Selection()
    {
        // Avoid a linear scan of all rows for every selected cell of a large rectangle.
        if (SelectedCells.Count <= 64)
            return SelectedCells.Select(c => (Items.IndexOf(c.Item), Columns.IndexOf(c.Column)));
        var positions = new Dictionary<object, int>(values.Length, ReferenceEqualityComparer.Instance);
        for (int i = 0; i < values.Length; i++) positions.Add(values[i], i);
        return SelectedCells.Select(c => (positions.GetValueOrDefault(c.Item, -1), Columns.IndexOf(c.Column)));
    }

    private static string? ReadClipboard() => Clipboard.ContainsText() ? Clipboard.GetText() : null;
    private static void WriteClipboard(string text) => Clipboard.SetText(text);
}
