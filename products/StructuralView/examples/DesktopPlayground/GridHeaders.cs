using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using VisualTreeHelper = System.Windows.Media.VisualTreeHelper;
using X = System.Windows;
using EditingDomain;
using Immutive.StructuralView.Editing;
using FormsGrid = Immutive.StructuralView.WinForms.StructureGrid;
using WpfGrid = Immutive.StructuralView.Wpf.StructureGrid;
using W = System.Windows.Controls;

internal static partial class Program
{
    private static void CheckLocalizedTransfer()
    {
        var culture = CultureInfo.GetCultureInfo("de-DE");
        var session = Shipment.StructureSchema.BeginEdit(new Shipment(new(10, 20),
            [new(7, -80.5m, 1), new(8, 5m, 1)], 1m, "Box"));
        var parcels = Shipment.StructureFields.Parcels.Source;
        using var left = FormsGrid.Create(session, parcels, culture: culture);
        using var right = WpfGrid.Create(session, parcels, culture: culture);
        right.Measure(new X.Size(700, 220));
        right.Arrange(new X.Rect(0, 0, 700, 220));
        right.UpdateLayout();
        left.ClearSelection();
        left.Rows[0].Cells[1].Selected = true;
        right.SelectedCells.Clear();
        right.SelectedCells.Add(new W.DataGridCellInfo(right.Items[1], right.Columns[1]));
        var copy = left.CopySelection();
        Assert(copy == "'-80,5" && right.PasteSelection(copy) == PasteResult.Applied &&
            session.Fields.Parcels.ByKey(8).Price.Value == -80.5m, "WinForms to WPF localized numeric clipboard");
        session.Fields.Parcels.ByKey(7).Price.Set(10m);
        copy = right.CopySelection();
        Assert(copy == "'-80,5" && left.PasteSelection(copy) == PasteResult.Applied &&
            session.Fields.Parcels.ByKey(7).Price.Value == -80.5m, "WPF to WinForms localized numeric clipboard");
    }

    private static void CheckHeaders()
    {
        CheckLocalizedTransfer();
        var session = Shipment.StructureSchema.BeginEdit(new Shipment(new(10, 20),
            [new(7, 5m, 2), new(8, 6m, 1), new(9, 6m, 1)], 1m, "Box"));
        session.EnableHistory(10);
        var source = Shipment.StructureFields.Parcels;
        string price = session.FieldId(source.All().Price);
        string quantity = session.FieldId(source.All().Quantity);
        var access = new EditAccess(EditMode.Editable);
        EditAccess Policy(EditMember member) => member.Id == price ? access : new(EditMode.Editable);
        var view = session.RowView(f => f.Parcels);
        using var left = FormsGrid.CreateView(session, source.Source, [], view, Policy, CultureInfo.InvariantCulture);
        using var right = WpfGrid.CreateView(session, source.Source, [], view, Policy, CultureInfo.InvariantCulture);
        void Arrange()
        {
            right.Measure(new System.Windows.Size(700, 220));
            right.Arrange(new System.Windows.Rect(0, 0, 700, 220));
            right.UpdateLayout();
        }
        void Select(int row, params int[] columns)
        {
            Arrange();
            left.ClearSelection();
            right.SelectedCells.Clear();
            foreach (int index in columns)
            {
                left.Rows[row].Cells[index].Selected = true;
                right.SelectedCells.Add(new W.DataGridCellInfo(right.Items[row], right.Columns[index]));
            }
        }

        void Command(int index, string name, string? expression = null)
        {
            var menu = left.Columns[index].HeaderCell.ContextMenuStrip!;
            menu.Show(new System.Drawing.Point(2, 2));
            try
            {
                if (expression != null) ((ToolStripTextBox)menu.Items["Filter"]!).Text = expression;
                menu.Items[name]!.PerformClick();
            }
            finally { menu.Close(); }
        }

        // Selecting price before the sort must keep selecting parcel 7 afterwards.
        Select(0, 1);
        Command(1, "Descending");
        Command(2, "ThenAscending");
        Assert(view.SortPriority(price) == -1 && view.SortPriority(quantity) == 2 &&
            left.Rows[0].Cells[0].Value?.ToString() == "8" && left.CopySelection() == "5" &&
            right.CopySelection() == "5" && right.Columns[1].Header is string heading && heading.Contains("↓1") &&
            !session.HasChanges, "Header order, ties and retained selection");
        // Narrow headers can clip the suffix. The column menu must still identify the active sort.
        // 狭い見出しで記号が欠けても、メニューから方向と優先順位を確認できる。
        void CheckSort(int column, string indicator)
        {
            var menu = left.Columns[column].HeaderCell.ContextMenuStrip!;
            menu.Show(new System.Drawing.Point(2, 2));
            try
            {
                Assert(menu.Items["ClearSort"]?.Text == "Clear sort · " + indicator &&
                    left.Columns[column].HeaderText.EndsWith(indicator, StringComparison.Ordinal) &&
                    right.Columns[column].Header is string title && title.EndsWith(indicator, StringComparison.Ordinal),
                    $"Expected the same sort in the menu and both headings: {indicator}");
            }
            finally { menu.Close(); }
        }
        CheckSort(1, "↓1 Descending");
        CheckSort(2, "↑2 Ascending");
        Command(1, "ApplyFilter", ">=6");
        Assert(view.FilterText(price) == ">=6" && !view.Filter(price, "bad") && left.RowCount == 2 && right.Items.Count == 2 &&
            view.Rows().Count == 2 && left.CopySelection() == null && right.CopySelection() == null,
            "Filtered target is no longer selectable");
        var filterMenu = left.Columns[1].HeaderCell.ContextMenuStrip!;
        filterMenu.Show(new System.Drawing.Point(2, 2));
        try
        {
            var filter = (ToolStripTextBox)filterMenu.Items["Filter"]!;
            var error = filterMenu.Items["FilterError"]!;
            string FilterState() =>
                $"menu visible={filterMenu.Visible}, viewport={filterMenu.ClientRectangle}, error visible={error.Visible} " +
                $"in {error.Bounds}, message='{error.Text}', description='{filter.AccessibleDescription}', " +
                $"text='{filter.Text}', selected='{filter.SelectedText}', focused={filter.Focused}, " +
                $"condition='{view.FilterText(price)}', rows={left.RowCount}/{right.Items.Count}, " +
                $"keys={string.Join(",", view.Rows().Select(r => r.Key))}, draft changed={session.HasChanges}";
            filter.Text = "bad";
            filterMenu.Items["ApplyFilter"]!.PerformClick();
            const string invalid = "Invalid condition. Previous filter retained.";
            Assert(filterMenu.Visible && error.Visible && error.Text == invalid &&
                filterMenu.ClientRectangle.Contains(error.Bounds) && error.Width > 0 && error.Height > 0 &&
                filter.AccessibleDescription == invalid && filter.SelectedText == "bad" &&
                view.FilterText(price) == ">=6" && left.RowCount == 2 && right.Items.Count == 2 &&
                view.Rows().Select(r => r.Key).SequenceEqual([8, 9]) && !session.HasChanges,
                $"Keep the invalid condition editable and the previous filter in effect: {FilterState()}");
            filter.Text = ">5";
            Assert(!error.Visible && filter.AccessibleDescription != invalid,
                $"Editing the condition clears its old diagnostic: {FilterState()}");
            filterMenu.Items["ApplyFilter"]!.PerformClick();
            Assert(!filterMenu.Visible && view.FilterText(price) == ">5" && !session.HasChanges,
                $"Accept a corrected filter without writing the draft: {FilterState()}");
        }
        finally { filterMenu.Close(); }
        Command(2, "Group");
        Command(1, "Group");
        Assert(left.Rows[0].HeaderCell.Value?.ToString() == "1 (2) / 6 (2)" &&
            right.HeadersVisibility == W.DataGridHeadersVisibility.All, "Two grouping levels and counts");
        left.CurrentCell = left.Rows[0].Cells[2];
        Command(2, "ToggleGroup");
        Assert(left.RowCount == 1 && right.Items.Count == 1 && view.Rows().Count == 2, "Collapse affects display only");
        view.ToggleGroup(8);
        Assert(view.Filter(price, ">100") && left.RowCount == 0 && right.Items.Count == 0 &&
            left.Columns[1].HeaderText.Contains(">100"), "No-match filter remains accessible");
        Command(1, "ClearGrid");
        Assert(left.RowCount == 3 && right.Items.Count == 3 && !session.HasChanges, "Reset header operations");
        Assert(view.FilterAny(price, ["6", "100"]) && left.RowCount == 2 && right.Items.Count == 2 &&
            left.Columns[1].HeaderText.Contains("2 selected") && right.Columns[1].Header is string applied &&
            applied.Contains("2 selected"), "Identify a host-supplied multi-value filter in both grids");
        Command(1, "ClearFilter");
        Assert(view.FilterValues(price).Count == 0 && left.RowCount == 3 && right.Items.Count == 3 &&
            !session.HasChanges, "Clear a host-supplied selection without editing the draft");

        // Native drag changes DisplayIndex, not the collection index used by a binding.
        left.Columns[2].DisplayIndex = right.Columns[2].DisplayIndex = 1;
        right.Columns[2].Width = new W.DataGridLength(120);
        Select(0, 1, 2);
        Assert(left.CopySelection() == "2\t5" && right.CopySelection() == "2\t5", "Copy in visual order");
        Assert(right.PasteSelection("3\t13") == PasteResult.Applied &&
            session.Fields.Parcels.ByKey(7).Quantity.Value == 3 && session.Fields.Parcels.ByKey(7).Price.Value == 13m,
            "Paste by visual order into bound cells");
        session.Undo();
        Assert(!session.HasChanges && left.CopySelection() == "2\t5", "Undo the whole pasted rectangle");
        session.Redo();
        Assert(right.CopySelection() == "3\t13", "Redo the whole pasted rectangle");
        session.Revert();

        Command(1, "HideColumn");
        right.Columns[1].Visibility = System.Windows.Visibility.Collapsed;
        Select(0, 2);
        Assert(left.PasteSelection("4\t21") == PasteResult.Denied && right.PasteSelection("4\t21") == PasteResult.Denied &&
            !session.HasChanges, "Skip the hidden price, protect the computed amount and avoid partial updates");
        Command(2, "ShowColumn1");
        right.Columns[1].Visibility = System.Windows.Visibility.Visible;
        view.GroupBy(price, true);
        Assert(Equals(left.Rows[0].HeaderCell.Value, "5 (1)"), "The first price group starts in model order");
        access = new(EditMode.Editable, AllowCopy: false);
        session.Refresh();
        Assert(left.Rows[0].HeaderCell.Value == null && !left.RowHeadersVisible &&
            right.HeadersVisibility == W.DataGridHeadersVisibility.Column, "Clear restricted native row headers in place");
        access = new(EditMode.Editable);
        session.Refresh();
        view.Sort(price, true);
        _ = left.Handle;
        var sortAction = left.Columns[1].HeaderCell.AccessibilityObject;
        Assert(!string.IsNullOrEmpty(sortAction.DefaultAction), "Offer a sort action on an allowed column");
        access = new(EditMode.Editable, AllowCopy: false);
        session.Refresh();
        Assert(!view.CanQuery(price) && view.SortPriority(price) == 0 && !left.Columns[1].HeaderText.Contains("↓"),
            "Copy restriction clears the header query");
        sortAction.DoDefaultAction();
        Assert(string.IsNullOrEmpty(sortAction.DefaultAction) && view.SortPriority(price) == 0,
            "The previous accessibility action must respect a revoked permission");
        left.Columns[1].DefaultCellStyle.BackColor = Color.Beige;
        access = new(EditMode.Hidden);
        session.Refresh();
        Assert(left.ColumnCount == 3 && right.Columns.Count == 3, "Permission change removes a column");
        access = new(EditMode.Editable);
        session.Refresh();
        Assert(left.Columns[2].DisplayIndex == 1 && right.Columns[2].DisplayIndex == 1 &&
            right.Columns[2].Width.Value == 120 && left[1, 0].InheritedStyle.BackColor == Color.Beige,
            "Restore order, width and column style by field after regeneration");
        sortAction.DoDefaultAction();
        Assert(view.SortPriority(price) == 0 && view.SortPriority(quantity) == 0,
            "An old accessible header must not act on a replacement column");

        // Hiding or copy-protecting an identity must also redact the generated form's group heading.
        string identity = session.FieldId(source.All().Id);
        EditAccess keyAccess = new(EditMode.Hidden);
        EditAccess KeyPolicy(EditMember member) => member.Id == identity ? keyAccess : new(EditMode.Editable);
        using var form = Immutive.StructuralView.WinForms.StructureEditor.Create(session, KeyPolicy, CultureInfo.InvariantCulture);
        using var panel = Immutive.StructuralView.Wpf.StructureEditor.Create(session, KeyPolicy, CultureInfo.InvariantCulture);
        void Captions(bool visible)
        {
            var captions = ((FlowLayoutPanel)form.Controls[0]).Controls.OfType<System.Windows.Forms.Label>().Select(l => l.Text);
            var labels = ((W.StackPanel)((W.ScrollViewer)panel.Content).Content).Children.OfType<W.TextBlock>().Select(t => t.Text);
            foreach (var items in new[] { captions, labels })
                Assert(items.Any(t => t.EndsWith("[7]", StringComparison.Ordinal)) == visible &&
                    items.Any(t => t.EndsWith("[Row 1]", StringComparison.Ordinal)) == !visible, "Respect key access in captions");
        }
        Captions(false);
        keyAccess = new(EditMode.ReadOnly, false);
        session.Refresh();
        Captions(false);
        keyAccess = new(EditMode.ReadOnly);
        session.Refresh();
        Captions(true);

        CheckNestedOrder();
        Console.WriteLine("Windows grid headers: sort, filter, groups, selection, layout, nested fields and protected paste");
    }

    private static void CheckNestedOrder()
    {
        var orders = Deliveries.StructureFields.Orders;
        var deliveries = Deliveries.StructureSchema.BeginEdit(new Deliveries(
            [new(7, 1, new("Tokyo", "HQ", 2), 10m), new(8, 2, new("Osaka", "West", 3), 20m),
             new(9, 1, new("Otsu", "East", 1), 15m)]));
        var places = deliveries.RowView(f => f.Orders);
        using var native = FormsGrid.CreateView(deliveries, orders.Source, [], places, culture: CultureInfo.InvariantCulture);
        using var managed = WpfGrid.CreateView(deliveries, orders.Source, [], places, culture: CultureInfo.InvariantCulture);
        int id = native.Columns.Cast<DataGridViewColumn>().Single(c => c.HeaderText == "Id").Index;
        var city = native.Columns.Cast<DataGridViewColumn>().Single(c => c.HeaderText.EndsWith("\nCity", StringComparison.Ordinal));
        Assert(Equals(managed.Columns[city.Index].Header, city.HeaderText), "Nested column heading");
        city.HeaderText = "City";
        managed.Columns[city.Index].Header = "City";
        string cityId = deliveries.FieldId(orders.All().ShipTo.City);
        string quantityId = deliveries.FieldId(orders.All().Quantity);

        // Copy the actual ID columns. Computing the expectation from the view would miss stale UI bindings.
        // 各表から ID 列をコピーし、期待順は共有ビューと独立に指定する。
        void CheckIds(params int[] expected)
        {
            native.ClearSelection();
            managed.SelectedCells.Clear();
            foreach (DataGridViewRow row in native.Rows) row.Cells[id].Selected = true;
            foreach (var item in managed.Items)
                managed.SelectedCells.Add(new W.DataGridCellInfo(item, managed.Columns[id]));
            string ids = string.Join("\r\n", expected);
            string? winFormsIds = native.CopySelection(), wpfIds = managed.CopySelection();
            Assert(winFormsIds == ids && wpfIds == ids,
                $"Expected {ids} in both native grids, got {winFormsIds} and {wpfIds}");
        }

        places.Sort(quantityId, true);
        CheckIds(8, 7, 9);
        places.Sort(cityId, false, append: true);
        CheckIds(8, 9, 7);
        Assert(city.HeaderText == "City ↑2 Ascending" && Equals(managed.Columns[city.Index].Header, city.HeaderText),
            "Sort equal quantities by the nested city");
        places.Sort(cityId, true, append: true);
        CheckIds(8, 7, 9);
        places.Sort(quantityId, null);
        CheckIds(7, 9, 8);
        Assert(city.HeaderText == "City ↓1 Descending" && Equals(managed.Columns[city.Index].Header, city.HeaderText) &&
            !deliveries.HasChanges, "Promote the nested key without editing the orders");
        places.Sort(cityId, false);
        Assert(city.HeaderText == "City ↑1 Ascending" && Equals(managed.Columns[city.Index].Header, city.HeaderText),
            "Flatten the header without losing its sort indicator");
        CheckIds(8, 9, 7);
        native.ClearSelection();
        native.Rows[0].Cells[city.Index].Selected = true;
        Assert(native.PasteSelection("Zurich") == PasteResult.Applied &&
            deliveries.Fields.Orders.ByKey(8).ShipTo.City.Value == "Zurich" &&
            deliveries.Fields.Orders.ByKey(7).ShipTo.City.Value == "Tokyo" &&
            deliveries.Fields.Orders.ByKey(9).ShipTo.City.Value == "Otsu" &&
            deliveries.Fields.Orders.Keys().SequenceEqual([7, 8, 9]), "Edit the sorted leaf without changing storage order");
        CheckIds(9, 7, 8);
        Assert(places.Filter(cityId, "=Zurich"), "Filter the edited city");
        CheckIds(8);
        Console.WriteLine("Nested city sort: quantity tie, promotion, reorder after editing order 8, filtered IDs in both grids");
    }

    private static void CheckGridOperations(int count, FormsGrid native, WpfGrid managed, EditRowView view,
        string price, string quantity, Action<string, Action> measure)
    {
        void Rows(int expected, int first)
        {
            Assert(native.RowCount == expected && managed.Items.Count == expected &&
                native.Rows[0].Cells[0].Value?.ToString() == first.ToString(CultureInfo.InvariantCulture),
                "Both grids show the expected count and first parcel");
        }

        measure("sort", () => view.Sort(price, true));
        Rows(count, count);
        measure("filter", () => Assert(view.Filter(price, ">" + (count / 2).ToString(CultureInfo.InvariantCulture)), "Filter prices"));
        Rows(count / 2, count);
        if (count == 50)
        {
            CheckHeaderAccess(native, managed, view, price, quantity);
            Rows(1, 50);
            Assert(view.Filter(price, ">25"), "Restore the original price filter");
            Rows(25, 50);
        }
        var hostRows = new System.Windows.Style(typeof(W.DataGridRow));
        managed.RowStyle = hostRows;
        measure("group", () => view.GroupBy(quantity, true));
        Rows(count / 2, count);
        managed.ScrollIntoView(managed.Items[0]);
        managed.UpdateLayout();
        var expectedGroup = $"1 ({count / 2})";
        Assert(Equals(native.Rows[0].HeaderCell.Value, expectedGroup) && managed.RowStyle == hostRows &&
            managed.ItemContainerGenerator.ContainerFromIndex(0) is W.DataGridRow row && Equals(row.Header, expectedGroup),
            "Count the filtered group using the host row style");
        string expected = string.Join("\r\n", Enumerable.Range(count / 2 + 1, count / 2).Reverse()
            .Select(i => FormattableString.Invariant($"{i}\t{i}\t1\t{i}")));
        string? copied = null, other = null;
        measure("copy", () =>
        {
            native.SelectAll();
            managed.SelectAllCells();
            copied = native.CopySelection();
            other = managed.CopySelection();
        });
        Assert(copied == expected && other == expected, "All selected rows agree with the independent parcel list");
        measure("collapse", () => view.ToggleGroup(count));
        Rows(1, count);
    }

    private static void CheckHeaderAccess(FormsGrid native, WpfGrid grid, EditRowView view, string price, string quantity)
    {
        void Layout() => grid.Dispatcher.Invoke(() => { }, X.Threading.DispatcherPriority.ApplicationIdle);
        DataGridColumnHeader? Find(X.DependencyObject node, int column)
        {
            if (node is DataGridColumnHeader header && header.Column == grid.Columns[column]) return header;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (Find(VisualTreeHelper.GetChild(node, i), column) is { } result) return result;
            return null;
        }

        // Read the names exposed to assistive technology, including the secondary sort.
        // 表示用文字列だけでなく、第2キーの追加・反転・解除後に支援技術に渡る名前を調べる。
        void CheckName(int column, string expected)
        {
            Layout();
            var header = Find(grid, column) ?? throw new InvalidOperationException($"Missing WPF header {column}");
            var wpf = UIElementAutomationPeer.CreatePeerForElement(header)?.GetName();
            var forms = native.Columns[column].HeaderCell.AccessibilityObject.Name;
            Assert(wpf == expected && forms == expected,
                $"Expected '{expected}' in both accessible names, WPF '{wpf}', WinForms '{forms}'");
        }
        view.Sort(quantity, false, append: true);
        CheckName(2, "Quantity ↑2 Ascending");
        view.Sort(quantity, true, append: true);
        CheckName(2, "Quantity ↓2 Descending");
        view.Sort(quantity, null);
        CheckName(2, "Quantity");
        Assert(view.SortPriority(price) == -1, "Removing a secondary key must keep the first sort");

        // Route the context-menu key to this WPF header only, without sending OS keystrokes.
        // OS 全体へのキー送信はせず、Price 見出しにだけメニューキーを届ける。
        Layout();
        var header = Find(grid, 1) ?? throw new InvalidOperationException("WPF Price header missing");
        var key = new X.Input.KeyEventArgs(Keyboard.PrimaryDevice, X.PresentationSource.FromVisual(grid), Environment.TickCount, Key.Apps)
            { RoutedEvent = Keyboard.KeyUpEvent, Source = header };
        InputManager.Current.ProcessInput(key);
        Layout();
        if (Mouse.Captured is not W.ContextMenu menu || menu.PlacementTarget != header)
            throw new InvalidOperationException($"WPF Price menu missing, handled={key.Handled}, capture={Mouse.Captured}");
        try
        {
            W.MenuItem Command(string name) => menu.Items.OfType<W.MenuItem>().Single(item => item.Name == name);
            var panel = menu.Items.OfType<W.MenuItem>().Select(item => item.Header).OfType<W.StackPanel>().Single();
            var filter = panel.Children.OfType<W.TextBox>().Single();
            var error = panel.Children.OfType<W.TextBlock>().Single();
            var peer = UIElementAutomationPeer.CreatePeerForElement(Command("ApplyFilter"))!;
            var apply = (IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!;
            string State() => $"open={menu.IsOpen}, menu={menu.RenderSize}, error={error.IsVisible}/{error.RenderSize}, " +
                $"message='{error.Text}', help='{AutomationProperties.GetHelpText(filter)}', text='{filter.Text}', " +
                $"selection='{filter.SelectedText}', filter='{view.FilterText(price)}', rows={grid.Items.Count}";
            Assert(Equals(Command("ClearSort").Header, "Clear sort · ↓1 Descending") && filter.Text == ">25",
                $"WPF current sort and filter: {State()}");
            filter.Text = "bad";
            apply.Invoke();
            Layout();
            Assert(menu.IsOpen && error.IsVisible && error.ActualWidth > 0 && error.ActualHeight > 0 &&
                error.Text == "Invalid condition. Previous filter retained." &&
                AutomationProperties.GetHelpText(filter) == error.Text && filter.SelectedText == "bad" &&
                view.FilterText(price) == ">25" && grid.Items.Count == 25, $"WPF invalid filter: {State()}");
            filter.SelectedText = ">49";
            Assert(!error.IsVisible && string.IsNullOrEmpty(AutomationProperties.GetHelpText(filter)),
                $"WPF filter edited: {State()}");
            apply.Invoke();
            Layout();
            Assert(!menu.IsOpen && view.FilterText(price) == ">49", $"WPF corrected filter: {State()}");
        }
        finally { menu.IsOpen = false; }
    }
}
