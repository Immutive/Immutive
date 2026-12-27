using System.Globalization;
using System.Windows.Automation;
using System.Windows.Forms.Integration;
using EditingDomain;
using EditingStorage;
using System.IO;
using Immutive.StructuralView.Editing;
using FormsEditor = Immutive.StructuralView.WinForms.StructureEditor;
using WpfEditor = Immutive.StructuralView.Wpf.StructureEditor;
using FormsGrid = Immutive.StructuralView.WinForms.StructureGrid;
using WpfGrid = Immutive.StructuralView.Wpf.StructureGrid;
using W = System.Windows.Controls;

internal static partial class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        if (args is ["--measure-grid"])
        {
            MeasureGridChange(10000);
            MeasureGridTimings(50);
            MeasureGridTimings(10000);
            return;
        }
        var shipment = new Shipment(new(10, 20), [new(7, 5m, 2), new(8, 6m, 1)], 1m, "Box");
        var session = Shipment.StructureSchema.BeginEdit(shipment);
        var price = session.FieldId(Shipment.StructureFields.Parcels.All().Price);
        var mode = EditMode.Editable;
        bool allowCopy = true;
        EditAccess Policy(EditMember member) => new(member.Id == price ? mode : EditMode.Editable, member.Id != price || allowCopy);
        session.ValidateWith(f => f.Fee.Value < 0 ? [
            f.Fee.Problem("Review fee", warning: true), f.Fee.Problem("Negative fee"), f.Fee.Problem("Fee too small")
        ] : []);

        // Both native controls observe one session on the same UI thread.
        // 同じ UI スレッドで二つの画面が一つのセッションを購読する。
        using var forms = FormsEditor.Create(session, Policy, CultureInfo.InvariantCulture);
        using var wpf = WpfEditor.Create(session, Policy, CultureInfo.InvariantCulture);
        // A typed repeat selects the same keyed table in both views.
        // 型付きの繰り返し指定で、両方の表を同じ行に結び付ける。
        var parcels = Shipment.StructureFields.Parcels.Source;
        using var leftGrid = FormsGrid.Create(session, parcels, Policy, CultureInfo.InvariantCulture);
        using var rightGrid = WpfGrid.Create(session, parcels, Policy, CultureInfo.InvariantCulture);
        // Extend the native menus without replacing the built-in clipboard commands.
        // 標準のコピー・貼り付けを残し、アプリ固有の操作を末尾に追加する。
        var formsMenu = leftGrid.ContextMenuStrip!;
        var wpfMenu = rightGrid.ContextMenu!;
        formsMenu.Items.Add(new ToolStripSeparator());
        formsMenu.Items.Add("Reset shipment", null, (_, _) => session.Revert());
        wpfMenu.Items.Add(new W.Separator());
        var resetItem = new W.MenuItem { Header = "Reset shipment" };
        resetItem.Click += (_, _) => session.Revert();
        wpfMenu.Items.Add(resetItem);
        // The summary receives formatted values only for permitted fields of this row.
        // 要約には、同じ行で表示・コピーを許可した子項目の値だけを渡す。
        var orders = Deliveries.StructureFields.Orders;
        var address = orders.All().ShipTo;
        var deliveries = Deliveries.StructureSchema.BeginEdit(new Deliveries(
            [new(7, 1, new("Tokyo", "HQ", 2), 10m), new(8, 2, new("Osaka", "West", 3), 20m)]));
        var column = deliveries.GroupColumn(address.Source,
            text => text(address.City) + (text(address.Site) is { } site ? " · " + site : ""));
        var siteId = deliveries.FieldId(address.Site);
        var addressMode = EditMode.Editable;
        bool redact = false;
        EditAccess AddressPolicy(EditMember m) =>
            new(m.Id == column.Id ? addressMode : EditMode.Editable, !redact || m.Id != siteId);
        // The left grid and the total use the same query. The right grid keeps storage order.
        // 左の表と合計は同じ抽出条件を使い、右の表は保存順を維持する。
        bool filterOrders = false;
        var orderView = deliveries.RowView(f => f.Orders,
            orderBy: r => filterOrders ? r.Price.Value : 0m, descending: true,
            filter: r => !filterOrders || r.Price.Value >= 10m,
            group: r => filterOrders ? (r.Quantity.Value == 1 ? "Single" : "Multiple") : null);
        using var leftOrders = FormsGrid.CreateView(deliveries, orders.Source, [column], orderView, AddressPolicy, CultureInfo.InvariantCulture);
        using var rightOrders = WpfGrid.CreateWithGroups(deliveries, orders.Source, [column], AddressPolicy, CultureInfo.InvariantCulture);
        if (args.Contains("--check"))
        {
            // Each scenario owns its session. Keep failures visible without suppressing independent checks.
            // 各検査には独立したセッションがある。失敗を残しつつ、他の検査も最後まで実行する。
            var failures = new List<Exception>();
            void Exercise(Action scenario)
            {
                try { scenario(); }
                catch (Exception failure)
                {
                    Console.Error.WriteLine(failure);
                    failures.Add(failure);
                }
            }
            Exercise(Check);
            Exercise(CheckAppearance);
            Exercise(CheckVisualAccess);
            Exercise(CheckAutomationClient);
            Exercise(() => CheckOrderTransfer(args.Contains("--clipboard")));
            Exercise(CheckHeaders);
            Exercise(CheckGridWrites);
            Exercise(CheckGridSequence);
            Exercise(() => MeasureGridChange(50));
            Exercise(() => MeasureDesktop(50));
            Exercise(() => MeasureDesktop(10000));
            Exercise(CheckSeconds);
            Exercise(() => LargeShipment(null));
            Exercise(ScalarLists);
            Exercise(() => NestedProducts(null));
            if (failures.Count > 0) throw new AggregateException(failures);
            return;
        }

        using var largeFont = new Font(forms.Font.FontFamily, forms.Font.SizeInPoints * 1.5f);
        using var window = new Form
        {
            AutoScaleDimensions = new SizeF(96, 96), AutoScaleMode = AutoScaleMode.Dpi,
            Width = 1140, Height = 740
        };
        MonitorDisplay(window, wpf, "Shipment");
        var split = new SplitContainer { Dock = DockStyle.Fill, Width = 1100, SplitterDistance = 550 };
        forms.Dock = DockStyle.Fill;
        split.Panel1.Controls.Add(forms);
        split.Panel2.Controls.Add(new ElementHost { Dock = DockStyle.Fill, Child = wpf });
        leftGrid.Dock = DockStyle.Bottom;
        leftGrid.Height = 185;
        split.Panel1.Controls.Add(leftGrid);
        split.Panel2.Controls.Add(new ElementHost { Dock = DockStyle.Bottom, Height = 185, Child = rightGrid });
        leftOrders.Dock = DockStyle.Bottom;
        leftOrders.Height = 140;
        split.Panel1.Controls.Add(leftOrders);
        split.Panel2.Controls.Add(new ElementHost { Dock = DockStyle.Bottom, Height = 140, Child = rightOrders });
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var update = new Button { Text = "Set price to 12", AutoSize = true };
        update.Click += (_, _) => session.Fields.Parcels.ByKey(7).Price.Set(12m);
        var reset = new Button { Text = "Reset shipment", AutoSize = true };
        reset.Click += (_, _) => session.Revert();
        var save = new Button { Text = "Save shipment in memory", AutoSize = true };
        var status = new System.Windows.Forms.Label { AutoSize = true };
        save.Click += async (_, _) =>
        {
            try
            {
                var accepted = await session.CommitAsync((value, _) => Task.FromResult<Shipment?>(value));
                status.Text = accepted ? "Saved" : "No changes or invalid input";
            }
            catch (ArgumentException) { status.Text = "Check the delivery interval"; }
        };
        var access = new ComboBox { AccessibleName = "Address access", DropDownStyle = ComboBoxStyle.DropDownList,
            AutoSize = true };
        access.Items.AddRange(Enum.GetValues<EditMode>().Cast<object>().ToArray());
        access.SelectedItem = EditMode.Editable;
        access.SelectedValueChanged += (_, _) =>
        {
            if (access.SelectedItem is not EditMode selected) return;
            addressMode = selected;
            deliveries.Refresh();
        };
        var blockSite = new CheckBox { Text = "Block site copying", AutoSize = true };
        blockSite.CheckedChanged += (_, _) => { redact = blockSite.Checked; deliveries.Refresh(); };
        var protect = new CheckBox { Text = "Read-only price", AutoSize = true };
        protect.CheckedChanged += (_, _) =>
        {
            mode = protect.Checked ? EditMode.ReadOnly : EditMode.Editable;
            update.Enabled = !protect.Checked;
            session.Refresh();
        };
        var block = new CheckBox { Text = "Block price copying", AutoSize = true };
        block.CheckedChanged += (_, _) => { allowCopy = !block.Checked; session.Refresh(); };
        var open = new Button { Text = "10,000 parcels", AutoSize = true };
        open.Click += (_, _) => LargeShipment(window);
        var products = new Button { Text = "Nested products", AutoSize = true };
        products.Click += (_, _) => NestedProducts(window);
        var filtered = new CheckBox { Text = "Left: price ≥ 10, grouped", AutoSize = true };
        filtered.CheckedChanged += (_, _) => { filterOrders = filtered.Checked; deliveries.Refresh(); };
        var total = new System.Windows.Forms.Label { AutoSize = true };
        void RefreshTotal() => total.Text = $"Total: {orderView.Rows().Sum(r => r.Fields.Price.Value * r.Fields.Quantity.Value)}";
        deliveries.Changed += (_, _) => RefreshTotal();
        orderView.Changed += (_, _) => RefreshTotal();
        RefreshTotal();
        var saveOrders = new Button { Text = "Save orders in memory", AutoSize = true };
        saveOrders.Click += async (_, _) =>
        {
            var accepted = await deliveries.CommitAsync((value, _) => Task.FromResult<Deliveries?>(value));
            status.Text = accepted ? "Orders saved" : "No changes or invalid input";
        };
        var find = new Button { Text = "Go to first issue", AutoSize = true };
        find.Click += (_, _) =>
        {
            foreach (var problem in session.Problems)
                if (leftGrid.TryReveal(problem) || forms.TryReveal(problem)) return;
            foreach (var problem in deliveries.Problems)
                if (leftOrders.TryReveal(problem) || rightOrders.TryReveal(problem)) return;
            status.Text = "No visible validation issues";
        };
        actions.Controls.AddRange(new Control[] { update, reset, save, protect, block, open, products,
            new System.Windows.Forms.Label { Text = "Address access", AutoSize = true }, access, blockSite, saveOrders,
            filtered, total, find, ThemePicker([leftGrid, leftOrders], [rightGrid, rightOrders], forms, wpf),
            TextScale(largeFont, forms, wpf, [leftGrid, leftOrders], [rightGrid, rightOrders]), status });
        window.Controls.Add(split);
        window.Controls.Add(actions);
        Application.Run(window);

        void Check()
        {
            var panel = (FlowLayoutPanel)forms.Controls[0];
            var stack = (W.StackPanel)((W.ScrollViewer)wpf.Content).Content;
            IEnumerable<TextBox> Left(string name) => panel.Controls.OfType<FlowLayoutPanel>()
                .SelectMany(p => p.Controls.OfType<TextBox>()).Where(b => b.AccessibleName == name);
            IEnumerable<W.TextBox> Right(string name) => stack.Children.OfType<W.StackPanel>()
                .SelectMany(p => p.Children.OfType<W.TextBox>()).Where(b => AutomationProperties.GetName(b) == name);
            var labels = new Immutive.StructuralView.StructureLabels
            {
                ResourceResolver = (key, language) =>
                    key == "EditorLabels.Copy" && language.Name == "fr-FR" ? "Copier" : null
            };
            var fr = CultureInfo.GetCultureInfo("fr-FR");
            using var frForms = FormsGrid.Create(session, parcels, culture: CultureInfo.InvariantCulture, labels: labels, language: fr);
            using var frWpf = WpfGrid.Create(session, parcels, culture: CultureInfo.InvariantCulture, labels: labels, language: fr);
            Assert(frForms.ContextMenuStrip!.Items["Copy"]!.Text == "Copier" &&
                frForms.ContextMenuStrip.Items["Paste"]!.Text == "Paste" &&
                frWpf.ContextMenu!.Items.OfType<W.MenuItem>().Single(i => i.Name == "Copy").Header.Equals("Copier"),
                "Custom UI translations and fallback");
            // Attach the same diagnostic to a read-only computed amount in both editors and grids.
            // 読み取り専用の計算列に対しても、フォームと表の両方で診断を表示し移動する。
            var sample = Shipment.StructureSchema.BeginEdit(shipment);
            var totalId = sample.FieldId(Shipment.StructureFields.Parcels.All().Total);
            string? target = null;
            var totalMode = EditMode.ReadOnly;
            EditAccess Access(EditMember member)
            {
                if (member.Id != totalId) return new(EditMode.Editable);
                target ??= member.Address;
                return new(totalMode);
            }
            using var form = FormsEditor.Create(sample, Access, CultureInfo.InvariantCulture);
            using var view = WpfEditor.Create(sample, Access, CultureInfo.InvariantCulture);
            using var grid = FormsGrid.Create(sample, parcels, Access, CultureInfo.InvariantCulture);
            using var table = WpfGrid.Create(sample, parcels, Access, CultureInfo.InvariantCulture);
            var problem = new EditProblem(target!, "Private total");
            sample.ValidateWith(_ => [problem]);
            Assert(form.TryReveal(problem) && view.TryReveal(problem) && grid.TryReveal(problem) && table.TryReveal(problem),
                "Locate computed field");
            Assert(grid.CurrentCell?.ErrorText == problem.Message, "Computed diagnostic missing");
            grid.Enabled = false;
            table.IsEnabled = false;
            Assert(!grid.TryReveal(problem) && !table.TryReveal(problem), "Skip disabled grids");
            grid.Enabled = true;
            table.IsEnabled = true;
            totalMode = EditMode.Hidden;
            sample.Refresh();
            Assert(!form.TryReveal(problem) && !view.TryReveal(problem) && !grid.TryReveal(problem) && !table.TryReveal(problem),
                "Hidden field selected");
            var summary = ((FlowLayoutPanel)form.Controls[0]).Controls.OfType<System.Windows.Forms.Label>();
            Assert(summary.Any(label => label.Text.Contains("restricted")) &&
                !summary.Any(label => label.Text.Contains(problem.Message)), "Hidden diagnostic not redacted");
            rightOrders.Measure(new System.Windows.Size(640, 180));
            rightOrders.Arrange(new System.Windows.Rect(0, 0, 640, 180));
            rightOrders.UpdateLayout();
            // Generated column order need not match constructor parameter order.
            // 生成列の順序はコンストラクター引数の順序と異なることがある。
            int addressIndex = leftOrders.Columns.OfType<DataGridViewButtonColumn>().Single().Index;
            W.DataGridColumn addressColumn = rightOrders.Columns.Single(c => Equals(c.Header, leftOrders.Columns[addressIndex].HeaderText));
            leftOrders.CurrentCell = leftOrders.Rows[0].Cells[addressIndex];
            rightOrders.CurrentCell = new W.DataGridCellInfo(rightOrders.Items[0], addressColumn);
            Assert(leftOrders.CurrentCell?.ColumnIndex == addressIndex && rightOrders.CurrentColumn == addressColumn,
                "Selected address column");
            var floor = deliveries.Fields.Orders.ByKey(7).ShipTo.Floor;
            floor.Set(0);
            var issue = deliveries.Problems.Single();
            Assert(issue.Code == "RangeAttribute" && leftOrders.TryReveal(issue) && rightOrders.TryReveal(issue),
                "Open the invalid group in both views");
            floor.Revert();
            Assert(!leftOrders.TryReveal(issue) && !rightOrders.TryReveal(issue), "Ignore corrected targets");
            leftOrders.OpenCurrentGroup()!.FindForm()!.Close();
            System.Windows.Window.GetWindow(rightOrders.OpenCurrentGroup()!)!.Close();
            addressMode = EditMode.Hidden;
            deliveries.Refresh();
            floor.Set(0);
            Assert(!leftOrders.TryReveal(issue) && !rightOrders.TryReveal(issue), "Restricted group");
            floor.Revert();
            addressMode = EditMode.Editable;
            deliveries.Refresh();
            leftOrders.CurrentCell = leftOrders.Rows[0].Cells[addressIndex];
            rightOrders.CurrentCell = new W.DataGridCellInfo(rightOrders.Items[0], rightOrders.Columns[addressIndex]);
            addressColumn = rightOrders.Columns[addressIndex];
            var leftAddress = leftOrders.OpenCurrentGroup() ?? throw new Exception("Missing WinForms detail");
            var rightAddress = rightOrders.OpenCurrentGroup() ?? throw new Exception("Missing WPF detail");
            var city = ((FlowLayoutPanel)leftAddress.Controls[0]).Controls.OfType<FlowLayoutPanel>()
                .SelectMany(p => p.Controls.OfType<TextBox>()).Single(b => b.AccessibleName == "City");
            var remote = ((W.StackPanel)((W.ScrollViewer)rightAddress.Content).Content).Children.OfType<W.StackPanel>()
                .SelectMany(p => p.Children.OfType<W.TextBox>()).Single(b => AutomationProperties.GetName(b) == "City");
            void CheckSinceOpen(int count)
            {
                string suffix = "Changed since opening " + count;
                Assert(leftAddress.FindForm()!.Text.EndsWith(suffix, StringComparison.Ordinal) &&
                    System.Windows.Window.GetWindow(rightAddress)!.Title.EndsWith(suffix, StringComparison.Ordinal),
                    "Independent detail baseline");
            }
            CheckSinceOpen(0);
            leftOrders.DefaultCellStyle.BackColor = Color.AliceBlue;
            leftOrders.StateColors = new(Color.Azure, Color.Khaki, Color.LightPink);
            rightOrders.Resources["StructuralView.ChangedBackground"] = System.Windows.Media.Brushes.Azure;
            Assert(city.BackColor == Color.AliceBlue && leftAddress.StateColors == leftOrders.StateColors &&
                remote.TryFindResource("StructuralView.ChangedBackground") == System.Windows.Media.Brushes.Azure &&
                rightOrders.ContextMenu!.TryFindResource("StructuralView.ChangedBackground") == System.Windows.Media.Brushes.Azure,
                "Live detail and menu resources");
            city.Text = "Kyoto";
            CheckSinceOpen(1);
            city.Text = "Tokyo";
            CheckSinceOpen(0);
            city.Text = "Kyoto";
            string Summary(int row) => leftOrders.Rows[row].Cells[addressIndex].Value?.ToString() ?? "";
            Assert(remote.Text == "Kyoto" && Summary(0).Contains("Kyoto · HQ"), "Live group summary");
            using var grouped = WpfGrid.CreateView(deliveries, orders.Source, [column], orderView, AddressPolicy, CultureInfo.InvariantCulture);
            filterOrders = true;
            deliveries.Refresh();
            for (int j = 0; j < grouped.Columns.Count; j++)
                Assert(grouped.ColumnFromDisplayIndex(j) == grouped.Columns[j], $"Column after refresh {j}");
            Assert(Summary(0).Contains("Osaka") && leftOrders.Rows[0].HeaderCell.Value?.ToString() == "Multiple"
                && rightOrders.Items.Count == 2 && remote.Text == "Kyoto", "Independent row order");
            deliveries.Fields.Orders.ByKey(8).Price.Set(5m);
            Assert(leftOrders.RowCount == 1 && grouped.Items.Count == 1 && rightOrders.Items.Count == 2 && Summary(0).Contains("Kyoto") &&
                orderView.Rows().Sum(r => r.Fields.Price.Value * r.Fields.Quantity.Value) == 10m, "Linked filter");
            deliveries.Fields.Orders.ByKey(8).Price.Revert();
            filterOrders = false;
            deliveries.Refresh();
            Console.WriteLine("Row views: independent order, grouping, filtered total");
            redact = true;
            deliveries.Refresh();
            Assert(!Summary(0).Contains("HQ"), "Protected summary");
            deliveries.Fields.Orders.Move(7, 1);
            remote.Text = "Kobe";
            Assert(city.Text == "Kobe" && Summary(1).Contains("Kobe"), "Move while open");
            addressMode = EditMode.ReadOnly;
            deliveries.Refresh();
            Assert(city.ReadOnly && remote.IsReadOnly, "Group read only");
            // Replace the open detail, then close the replacement after a row move.
            // 別の行の詳細に切り替え、行を移動してから閉じる。
            leftOrders.CurrentCell = leftOrders.Rows[0].Cells[addressIndex];
            rightOrders.CurrentCell = new W.DataGridCellInfo(rightOrders.Items[0], rightOrders.Columns[addressIndex]);
            var nextLeft = leftOrders.OpenCurrentGroup() ?? throw new Exception("Missing second WinForms detail");
            var nextRight = rightOrders.OpenCurrentGroup() ?? throw new Exception("Missing second WPF detail");
            Assert(leftOrders.CurrentCell?.RowIndex == 0 && rightOrders.CurrentItem == rightOrders.Items[0],
                "Switching details must preserve the new cell");
            deliveries.Fields.Orders.Move(8, 1);
            nextLeft.FindForm()!.Close();
            System.Windows.Window.GetWindow(nextRight)!.Close();
            Assert(leftOrders.CurrentCell == leftOrders.Rows[1].Cells[addressIndex] &&
                rightOrders.CurrentItem == rightOrders.Items[1] && rightOrders.CurrentColumn == rightOrders.Columns[addressIndex],
                "Return to the moved address cell");
            Console.WriteLine("Group navigation: switch and restore moved cell");
            leftAddress = leftOrders.OpenCurrentGroup() ?? throw new Exception("Reopen WinForms detail");
            rightAddress = rightOrders.OpenCurrentGroup() ?? throw new Exception("Reopen WPF detail");
            addressMode = EditMode.Disabled;
            deliveries.Refresh();
            Assert(leftAddress.IsDisposed && !rightAddress.IsEnabled && leftOrders.OpenCurrentGroup() == null,
                "Close restricted details");
            addressMode = EditMode.Hidden;
            deliveries.Refresh();
            Assert(leftOrders.ColumnCount == 3 && rightOrders.Columns.Count == 3, "Hide group");
            addressMode = EditMode.Editable;
            deliveries.Refresh();
            deliveries.Fields.Orders.Move(7, 1);
            leftOrders.ClearSelection();
            foreach (DataGridViewCell cell in leftOrders.Rows[0].Cells)
                if (cell is DataGridViewButtonCell || !cell.ReadOnly) cell.Selected = true;
            Assert(leftOrders.PasteSelection("3\t9\t4") != PasteResult.Applied &&
                deliveries.Fields.Orders.ByKey(8).Quantity.Value == 2, "Group paste");
            Console.WriteLine("Group columns: editing, summary, row move, read only, redaction");
            void SelectPrices(int height = 2, int width = 2)
            {
                // Realize the grid before addressing WPF's virtualized cell selection.
                // WPF の仮想化されたセルを選択する前に、表示列を確定する。
                rightGrid.Measure(new System.Windows.Size(640, 200));
                rightGrid.Arrange(new System.Windows.Rect(0, 0, 640, 200));
                rightGrid.UpdateLayout();
                leftGrid.ClearSelection();
                rightGrid.SelectedCells.Clear();
                for (int i = 0; i < height; i++)
                    for (int j = 1; j <= width; j++)
                    {
                        leftGrid.Rows[i].Cells[j].Selected = true;
                        var column = rightGrid.ColumnFromDisplayIndex(j);
                        Assert(column.DisplayIndex == j && column == rightGrid.Columns[j] &&
                            rightGrid.Items.IndexOf(rightGrid.Items[i]) == i, $"Grid coordinate {i},{j}");
                        rightGrid.SelectedCells.Add(new W.DataGridCellInfo(rightGrid.Items[i], column));
                    }
                Assert(rightGrid.SelectedCells.Count == height * width, "Distinct selected cells");
            }

            Assert(leftGrid.ColumnCount == 4 && rightGrid.Columns.Count == 4, "Grid shape");
            SelectPrices();
            const string before = "5\t2\r\n6\t1";
            const string after = "12\t3\r\n8\t4";
            Assert(leftGrid.CopySelection() == before && rightGrid.CopySelection() == before, "Display order");
            void WpfClick(W.MenuItem item) => item.RaiseEvent(new System.Windows.RoutedEventArgs(W.MenuItem.ClickEvent));
            W.MenuItem Command(string name) => wpfMenu.Items.OfType<W.MenuItem>().Single(item => item.Name == name);
            formsMenu.Items["SelectAll"]!.PerformClick();
            WpfClick(Command("SelectAll"));
            const string full = "7\t5\t2\t10\r\n8\t6\t1\t6";
            Assert(leftGrid.CopySelection() == full && rightGrid.CopySelection() == full, "Keys and calculated totals");
            SelectPrices(1, 1);
            Assert(leftGrid.PasteSelection(after) == PasteResult.Applied, "Expand from one cell");
            SelectPrices();
            Assert(rightGrid.CopySelection() == after && rightGrid.PasteSelection("7") == PasteResult.Applied &&
                leftGrid.CopySelection() == "7\t3\r\n8\t4", "Shrink without tiling");
            WpfClick(resetItem);
            Assert(!session.HasChanges, "Custom WPF menu");
            SelectPrices(1, 2);
            Assert(rightGrid.PasteSelection("9\r\n10") == PasteResult.Applied, "Replace row with column");
            SelectPrices();
            Assert(leftGrid.CopySelection() == "9\t2\r\n10\t1", "Only source footprint changes");
            formsMenu.Items[formsMenu.Items.Count - 1].PerformClick();
            Assert(!session.HasChanges, "Custom Forms menu");
            SelectPrices(1, 1);
            Assert(leftGrid.PasteSelection("10\n11\n12") == PasteResult.Shape &&
                rightGrid.PasteSelection("10\t2\t3") == PasteResult.Denied &&
                leftGrid.PasteSelection("9\t1\n7") == PasteResult.Shape &&
                rightGrid.PasteSelection("8\t1\n9\tx") == PasteResult.Invalid &&
                !session.HasChanges, "No clipping or partial writes");
            SelectPrices();
            allowCopy = false;
            session.Refresh();
            Assert(leftGrid.CopySelection() == null && rightGrid.CopySelection() == null, "Copy permission");
            allowCopy = true;
            session.Refresh();
            if (args.Contains("--clipboard"))
            {
                // Only the disposable Windows runner opts in to replacing its clipboard.
                // 使い捨ての Windows ランナーでのみクリップボードの書き換えを有効にする。
                formsMenu.Items["Copy"]!.PerformClick();
                Assert(System.Windows.Clipboard.GetText() == before, "Read WinForms clipboard in WPF");
                System.Windows.Clipboard.SetText(after);
                SelectPrices(1, 1);
                formsMenu.Items["Paste"]!.PerformClick();
                SelectPrices();
                Assert(rightGrid.CopySelection() == after, "Read WPF clipboard in WinForms");
                Clipboard.SetText("sentinel");
                WpfClick(Command("Copy"));
                Assert(Clipboard.GetText() == after, "Read WPF menu copy in WinForms");
                Clipboard.SetText(before);
                SelectPrices(1, 1);
                WpfClick(Command("Paste"));
                SelectPrices();
                Assert(leftGrid.CopySelection() == before, "Read WinForms clipboard in WPF menu");
                session.Revert();
                Console.WriteLine("Windows clipboard: WinForms <-> WPF");
            }
            Assert(leftGrid.PasteSelection("12\t3\r\n8\tx") == PasteResult.Invalid &&
                !session.HasChanges && rightGrid.CopySelection() == before, "No partial writes");
            Assert(rightGrid.PasteSelection(after + "\r\n") == PasteResult.Applied &&
                leftGrid.CopySelection() == after && Left("Total").Select(t => t.Text).SequenceEqual(["36", "32"]) &&
                Right("Total").Select(t => t.Text).SequenceEqual(["36", "32"]), "WPF to WinForms");
            Assert(rightGrid.PasteSelection("13\t5\r\n9\tx") == PasteResult.Invalid &&
                leftGrid.CopySelection() == after && rightGrid.CopySelection() == after, "Keep all four edited cells");
            mode = EditMode.ReadOnly;
            session.Refresh();
            Assert(leftGrid.PasteSelection(before) == PasteResult.Denied &&
                rightGrid.CopySelection() == after, "Protected rectangle");
            mode = EditMode.Editable;
            session.Refresh();
            Assert(leftGrid.PasteSelection(before) == PasteResult.Applied &&
                !session.HasChanges && rightGrid.CopySelection() == before, "WinForms to WPF");
            leftGrid.Rows[0].Cells[0].Selected = true;
            Assert(leftGrid.CopySelection() == null, "Reject non-rectangular selection");
            leftGrid.ClearSelection();
            leftGrid.Rows[0].Cells[0].Selected = true;
            Assert(leftGrid.PasteSelection("99") != PasteResult.Applied, "Protect key");
            session.Fields.Parcels.Move(8, 0);
            SelectPrices();
            Assert(rightGrid.CopySelection() == "6\t1\r\n5\t2", "Row order");
            Assert(leftGrid.PasteSelection(after) == PasteResult.Applied &&
                session.Fields.Parcels.ByKey(8).Price.Value == 12m, "Stable row keys");
            session.Revert();
            Console.WriteLine("Desktop grids: 2x2 TSV, rollback, permissions, row order");
            Assert(Left("Id").First().ReadOnly && Right("Total").First().IsReadOnly, "Key or calculation editable");
            Left("Price").First().Text = "12";
            Assert(Right("Price").First().Text == "12" && Right("Total").First().Text == "24" &&
                shipment.Parcels[0].Price == 5 && session.HasChanges, "WinForms to WPF");
            var row = (W.StackPanel)Right("Price").First().Parent;
            Assert(row.Children.OfType<W.TextBlock>().Any(t => t.Text.Contains("Original 5")), "Original missing");
            row.Children.OfType<W.Button>().Single().RaiseEvent(new System.Windows.RoutedEventArgs(W.Button.ClickEvent));
            Assert(!session.HasChanges && Left("Price").First().Text == "5", "Field undo");
            Right("Price").Last().Text = "1e-";
            Assert(Left("Price").Last().Text == "1e-" && session.HasInvalidInput, "Incomplete input");
            void CheckDescription(string name, string expected)
            {
                var description = Left(name).Last().AccessibleDescription;
                Assert(description == expected && AutomationProperties.GetHelpText(Right(name).Last()) == expected,
                    $"Accessible diagnostics for {name}: {description}");
            }
            CheckDescription("Price", "Invalid input");
            Right("Price").Last().Text = "17";
            CheckDescription("Price", "");
            Assert(!session.HasInvalidInput && Left("Price").Last().Text == "17", "Correction");
            session.Fields.Window.Start.Set(20);
            var interval = session.Problems.First(p => p.Code == "InvalidRange");
            Assert(forms.TryReveal(interval) && wpf.TryReveal(interval), "Find invalid interval");
            session.Revert();
            var quantity = session.Fields.Parcels.ByKey(7).Quantity;
            quantity.Set(0);
            var invalid = session.Problems.Single();
            Assert(leftGrid.TryReveal(invalid) && rightGrid.TryReveal(invalid), "Find invalid cell");
            quantity.Revert();
            Assert(!leftGrid.TryReveal(invalid) && !rightGrid.TryReveal(invalid), "Corrected row");
            session.Fields.Fee.Set(-1m);
            Assert(((W.StackPanel)Right("Fee").Single().Parent).Children.OfType<W.TextBlock>()
                .Any(t => t.Text.Contains("Negative fee") && t.Text.Contains("Fee too small") && t.Text.Contains("Review fee")),
                "Missing simultaneous diagnostics");
            CheckDescription("Fee", "Negative fee · Fee too small · Review fee");
            var feeProblems = session.Problems.ToArray();
            Assert(feeProblems.Length == 3 && feeProblems.All(p => forms.TryReveal(p) && wpf.TryReveal(p)), "Find fee diagnostics");
            session.Revert();
            CheckDescription("Fee", "");
            Assert(!feeProblems.Any(p => forms.TryReveal(p) || wpf.TryReveal(p)), "Corrected fee");
            session.Fields.Parcels.ByKey(7).Price.Set(9m);
            Assert(Left("Price").First().Text == "9" && Right("Price").First().Text == "9", "External write");
            mode = EditMode.ReadOnly;
            session.Refresh();
            Assert(Left("Price").First().ReadOnly && Right("Price").First().IsReadOnly, "Read only");
            mode = EditMode.Disabled;
            session.Refresh();
            Assert(!Left("Price").First().Enabled && !Right("Price").First().IsEnabled, "Disabled");
            mode = EditMode.Hidden;
            session.Refresh();
            Assert(leftGrid.ColumnCount == 3 && rightGrid.Columns.Count == 3, "Hidden column");
            Assert(!Left("Price").Any() && !Right("Price").Any(), "Hidden");
            mode = EditMode.Editable;
            session.Refresh();
            Assert(!session.CommitAsync((_, _) => Task.FromResult<Shipment?>(null)).GetAwaiter().GetResult()
                && session.HasChanges, "Rejected save");
            Assert(session.CommitAsync((v, _) => Task.FromResult<Shipment?>(v)).GetAwaiter().GetResult()
                && !session.HasChanges, "Save");
            Left("Price").First().Text = "13";
            session.Revert();
            Assert(Right("Price").First().Text == "9", "New baseline");
            var detached = Right("Price").First();
            wpf.Dispose();
            session.Fields.Parcels.ByKey(7).Price.Set(11m);
            Assert(detached.Text == "9" && Left("Price").First().Text == "11", "Detach");
            forms.Dispose();
            session.Refresh();
            Console.WriteLine("WinForms + WPF: 5 -> 12 -> 5 -> 9 (saved)");

            // The form projection also separates product 7 in two depots.
            // ネストはフォームで表示し、倉庫ごとに同じ商品番号を使う。
            var nested = Dispatch.StructureSchema.BeginEdit(new Dispatch([
                new(1, [new(7, "Pen", 5m, 1)]), new(2, [new(7, "Bag", 3m, 1)])]));
            using var nestedForms = FormsEditor.Create(nested, culture: CultureInfo.InvariantCulture);
            using var nestedWpf = WpfEditor.Create(nested, culture: CultureInfo.InvariantCulture);
            var prices = ((FlowLayoutPanel)nestedForms.Controls[0]).Controls.OfType<FlowLayoutPanel>()
                .SelectMany(p => p.Controls.OfType<TextBox>()).Where(b => b.AccessibleName == "Price").ToArray();
            var targets = ((W.StackPanel)((W.ScrollViewer)nestedWpf.Content).Content).Children.OfType<W.StackPanel>()
                .SelectMany(p => p.Children.OfType<W.TextBox>()).Where(b => AutomationProperties.GetName(b) == "Price").ToArray();
            prices[1].Text = "17";
            Assert(targets[0].Text == "5" && targets[1].Text == "17" &&
                nested.Fields.Depots.ByKey(2).Products.ByKey(7).Price.Value == 17, "Nested duplicate keys");
            targets[1].Text = "3";
            Assert(!nested.HasChanges && prices[1].Text == "3", "Nested reset");
            Console.WriteLine("Windows: nested forms preserve depot and product identity");
        }
    }

    private static void ScalarLists()
    {
        var session = Scores.StructureSchema.BeginEdit(new Scores([5, 5]));
        var rows = session.Fields.Values;
        var source = Scores.StructureFields.Values.Source;
        var first = rows.ByIndex(0).Problem("First").Target;
        var list = session.RepeatId(source);
        bool hideFirst = false, hideList = false;
        EditAccess Policy(EditMember member) => new(hideFirst && member.Address == first || hideList && member.Id == list
            ? EditMode.Hidden : EditMode.Editable);
        using var form = FormsEditor.Create(session, Policy, CultureInfo.InvariantCulture);
        using var view = WpfEditor.Create(session, Policy, CultureInfo.InvariantCulture);
        using var left = FormsGrid.Create(session, source, Policy, CultureInfo.InvariantCulture);
        using var right = WpfGrid.Create(session, source, Policy, CultureInfo.InvariantCulture);
        var native = ((FlowLayoutPanel)form.Controls[0]).Controls;
        var managed = ((W.StackPanel)((W.ScrollViewer)view.Content).Content).Children;
        void Message(string expected, string excluded)
        {
            // Collection rules run against the rebuilt candidate before storage.
            // 一覧全体の規則は保存前に構築したモデルで評価する。
            Assert(!session.CommitAsync((_, _) => throw new Exception("Invalid scores reached storage."))
                .GetAwaiter().GetResult(), "Invalid scalar list");
            string a = native[0].Text, b = ((W.TextBlock)managed[0]).Text;
            Assert(a == b && a.Contains(expected) && !a.Contains(excluded),
                $"List diagnostic expected '{expected}', got WinForms '{a}', WPF '{b}', hidden row={hideFirst}, list={hideList}");
        }
        left.ClearSelection();
        left.Rows[1].Cells[0].Selected = true;
        var rejected = left.PasteSelection("-1");
        Assert(rejected == PasteResult.Invalid && !session.HasChanges,
            $"Invalid scalar paste should roll back, got {rejected}, modified={session.HasChanges}");
        rows.ByIndex(1).Set(-1);
        string Pair() => $"[{rows.ByIndex(0).Value}, {rows.ByIndex(1).Value}]";
        Assert(rows.ByIndex(0).Value == 5 && rows.ByIndex(1).Value == -1, $"Expected [5, -1], got {Pair()}");
        const string detail = "Scores must be non-negative.";
        Message(detail, "restricted");
        hideFirst = true;
        session.Refresh();
        Message("restricted", detail);
        hideList = true;
        session.Refresh();
        Message("restricted", detail);
        hideFirst = hideList = false;
        rows.Move(1, 0);
        rows.Add(7);
        rows.RemoveAt(1);
        Message(detail, "restricted");
        Assert(left.RowCount == 2 && right.Items.Count == 2,
            $"Expected two rows after move, addition and removal, got WinForms {left.RowCount}, WPF {right.Items.Count}");
        var headers = left.Rows.Cast<DataGridViewRow>().Select(row => row.HeaderCell.Value?.ToString()).ToArray();
        Assert(headers.SequenceEqual(["0", "1"]), $"Expected indices 0,1, got {string.Join(",", headers)}");
        var heading = ((W.TextBlock)managed[3]).Text;
        Assert(native[1].Text.EndsWith("[0]") && heading.EndsWith("[1]"),
            $"Incorrect storage positions in forms '{native[1].Text}', '{heading}'");
        right.Measure(new System.Windows.Size(640, 200));
        right.Arrange(new System.Windows.Rect(0, 0, 640, 200));
        right.UpdateLayout();
        right.SelectedCells.Clear();
        right.SelectedCells.Add(new W.DataGridCellInfo(right.Items[0], right.Columns[0]));
        var repaired = right.PasteSelection("8");
        Assert(repaired == PasteResult.Applied && rows.ByIndex(0).Value == 8 && rows.ByIndex(1).Value == 7,
            $"Expected [8, 7] from WPF, got {Pair()}, paste={repaired}");
        Assert(session.Problems.Count == 0 && native[0].Text == "" && ((W.TextBlock)managed[0]).Text == "",
            $"Stale diagnostic after correction, remaining issues={session.Problems.Count}");
        Console.WriteLine("Windows: scalar list positions, duplicate values and restricted diagnostics");
    }

    // The nested grids and summary share a draft, even when the two depots have the same product ID.
    // 同じ商品番号が複数の倉庫にあっても両方の子表と集計は同じ下書きを参照する。
    private static void NestedProducts(Form? owner)
    {
        var session = Dispatch.StructureSchema.BeginEdit(new Dispatch([
            new(1, [new(7, "Pen", 5m, 1)]),
            new(2, [new(7, "Bag", 3m, 1), new(8, "Tea", 6m, 2)])]));
        session.EnableHistory(12);
        var depots = session.Fields.Depots;
        var first = depots.ByKey(1).Products.ByKey(7).Price;
        var products = depots.ByKey(2).Products;
        var target = products.ByKey(7).Price;
        var next = products.ByKey(8).Price;
        var source = Dispatch.StructureFields.Depots.Source;
        string parent = session.RepeatId(source);
        var mode = EditMode.Editable;
        bool copy = true, filter = false, lockAfterInput = false;
        EditAccess Policy(EditMember item) => item.Id == parent ? new(mode, copy)
            : new(lockAfterInput && item.Id == target.Id && target.Value == 15m ? EditMode.ReadOnly : EditMode.Editable);
        var view = session.RowView(f => f.Depots, filter: r => !filter || r.Products.Count == 1);
        using var left = FormsGrid.CreateView(session, source, [], view, Policy, CultureInfo.InvariantCulture);
        using var right = WpfGrid.Create(session, source, Policy, CultureInfo.InvariantCulture);
        using var window = new Form { Text = "Depots · open Products with Enter · Esc returns to the depot",
            Width = 1130, Height = 450 };
        var split = new SplitContainer { Dock = DockStyle.Fill, Width = 1100, SplitterDistance = 550 };
        left.Dock = DockStyle.Fill;
        split.Panel1.Controls.Add(left);
        split.Panel2.Controls.Add(new ElementHost { Dock = DockStyle.Fill, Child = right });
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var move = new Button { Text = "Move depot 2", AutoSize = true };
        var undo = new Button { Text = "Undo", AutoSize = true };
        var redo = new Button { Text = "Redo", AutoSize = true };
        var reset = new Button { Text = "Restore depot 2 / product 7", AutoSize = true };
        var restrict = new CheckBox { Text = "Read only", AutoSize = true };
        var summary = new System.Windows.Forms.Label { AutoSize = true };
        move.Click += (_, _) => depots.Move(2, depots.Keys()[0] == 2 ? 1 : 0);
        undo.Click += (_, _) => session.Undo();
        redo.Click += (_, _) => session.Redo();
        reset.Click += (_, _) => products.Revert(7);
        restrict.CheckedChanged += (_, _) =>
        {
            mode = restrict.Checked ? EditMode.ReadOnly : EditMode.Editable;
            session.Refresh();
        };
        void Refresh()
        {
            move.Enabled = reset.Enabled = mode == EditMode.Editable;
            undo.Enabled = move.Enabled && session.CanUndo;
            redo.Enabled = move.Enabled && session.CanRedo;
            summary.Text = $"Product 7 · both depots: {first.Value + target.Value}";
        }
        session.Changed += (_, _) => Refresh();
        Refresh();
        var theme = ThemePicker([left], [right]);
        actions.Controls.AddRange(new Control[] { move, undo, redo, reset, restrict, theme, summary });
        window.Controls.Add(split);
        window.Controls.Add(actions);
        Exception? failure = null;
        if (owner == null)
        {
            window.Shown += (_, _) =>
            {
                try { Check(); }
                catch (Exception error) { failure = error; }
                finally { window.Close(); }
            };
        }
        window.ShowDialog(owner);
        if (failure != null) throw new InvalidOperationException("Nested grid check failed.", failure);

        void Check()
        {
            void ReviewDepot() => session.ValidateWith(_ => [target.Problem("Review depot 2", warning: true)]);
            ReviewDepot();
            var warning = session.Problems.Single();
            Assert(left.TryReveal(warning) && right.TryReveal(warning), "Show the nested diagnostic");
            right.UpdateLayout();
            var native = left.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<FormsGrid>()).Single();
            WpfGrid Child(int row)
            {
                var cell = right.Columns[1].GetCellContent(right.Items[row]) as W.ContentControl;
                if (cell?.Content is not W.DockPanel panel)
                    throw new InvalidOperationException($"WPF parent row {row}, expected child panel, got {cell?.Content?.GetType().Name ?? "null"}");
                return panel.Children.OfType<WpfGrid>().Single();
            }
            var managed = Child(1);
            theme.SelectedIndex = 2;
            Assert(native.DefaultCellStyle.BackColor == Color.AliceBlue && native.StateColors == left.StateColors &&
                managed.TryFindResource("StructuralView.WarningBackground") == System.Windows.Media.Brushes.Khaki,
                "Open child grids follow their host");
            Assert(native.RowCount == 2 && managed.Items.Count == 2 && native.Visible,
                $"Expected two visible rows, WinForms={native.RowCount} ({native.Bounds}, visible={native.Visible}), WPF={managed.Items.Count}");
            Assert(native.Rows[0].HeaderCell.Value?.ToString() == "2 / 1" &&
                managed.HeadersVisibility == W.DataGridHeadersVisibility.All, "Parent and child row positions");
            Assert(native.AccessibleName == AutomationProperties.GetName(managed),
                $"Nested control names differ, WinForms '{native.AccessibleName}', WPF '{AutomationProperties.GetName(managed)}'");
            int price = native.Columns.Cast<DataGridViewColumn>().Single(c => c.HeaderText == "Price").Index;
            void Select()
            {
                right.UpdateLayout();
                managed.UpdateLayout();
                native.ClearSelection();
                native.Rows[0].Cells[price].Selected = true;
                managed.SelectedCells.Clear();
                managed.SelectedCells.Add(new W.DataGridCellInfo(managed.Items[0], managed.Columns[price]));
            }
            Select();
            Assert(native.CopySelection() == "3" && managed.CopySelection() == "3", "Nested review target");
            left.ClearSelection();
            left.Rows[0].Cells[1].Selected = left.Rows[1].Cells[1].Selected = true;
            Assert(left.CopySelection() == null && left.PasteSelection("9\n10") == PasteResult.Denied &&
                managed.PasteSelection("1\n2\n3") == PasteResult.Shape, "Never paste across parent boundaries");
            lockAfterInput = true;
            Assert(native.PasteSelection("15\n9") == PasteResult.Denied && !session.HasChanges,
                "Reject the whole paste when a child permission changes");
            lockAfterInput = false;
            Assert(managed.PasteSelection("17\n9") == PasteResult.Applied &&
                target.Value == 17m && next.Value == 9m && first.Value == 5m &&
                native.CopySelection() == "17", "Only depot 2 changes, both views follow");
            Assert(session.Undo() && target.Value == 3m && session.Redo() && next.Value == 9m, "Nested history");
            // Only depot 2 exceeds the limit. Depot 1 also has a product 7.
            const string limit = "Depot total exceeds 25";
            session.ValidateWith(_ => target.Value + next.Value > 25m
                ? [target.Problem(limit), next.Problem(limit)] : []);
            IReadOnlyList<EditProblem> RevealTotal()
            {
                var current = session.Problems;
                Assert(current.SequenceEqual([target.Problem(limit), next.Problem(limit)]) &&
                    !left.TryReveal(first.Problem(limit)) && !right.TryReveal(first.Problem(limit)),
                    "The total must target only the two prices in depot 2");
                for (int row = 0; row < current.Count; row++)
                    Assert(left.TryReveal(current[row]) && native.CurrentCell == native[price, row] &&
                        right.TryReveal(current[row]) && managed.CurrentItem == managed.Items[row] &&
                        managed.CurrentColumn == managed.Columns[price], $"Reveal depot 2 price in row {row}");
                return current;
            }
            var excess = RevealTotal();
            next.Set(8m);
            Assert(session.Problems.Count == 0 && !excess.Any(p => left.TryReveal(p) || right.TryReveal(p)),
                "At the exact limit both price diagnostics must disappear");
            Assert(session.Undo() && next.Value == 9m, "Undo the correction");
            RevealTotal();
            ReviewDepot();
            first.Set(12m);
            products.Revert(7);
            Assert(first.Value == 12m && target.Value == 3m && next.Value == 9m, "Revert one child only");
            depots.Move(2, 0);
            Assert(native.Rows[0].HeaderCell.Value?.ToString() == "1 / 1", "Update the heading after a parent move");
            Select();
            Assert(native.PasteSelection("19") == PasteResult.Applied && target.Value == 19m &&
                first.Value == 12m && managed.CopySelection() == "19", "Nested edit follows moved parent");
            native.CurrentCell = native[price, 0];
            var restore = native.ContextMenuStrip!.Items["Restore"]!;
            restore.PerformClick();
            Assert(target.Value == 3m && first.Value == 12m && next.Value == 9m &&
                session.Undo() && target.Value == 19m, "Restore only the moved parent's selected field");
            mode = EditMode.ReadOnly;
            copy = false;
            session.Refresh();
            restore.PerformClick();
            Assert(target.Value == 19m && native.CopySelection() == null && managed.CopySelection() == null &&
                native.PasteSelection("6") == PasteResult.Denied && managed.PasteSelection("6") == PasteResult.Denied,
                "Parent access restricts both children");
            ((Panel)native.Parent!).Controls.OfType<Button>().Single().PerformClick();
            ((W.DockPanel)managed.Parent).Children.OfType<W.Button>().Single()
                .RaiseEvent(new System.Windows.RoutedEventArgs(W.Button.ClickEvent));
            Assert(left.CurrentCell == left.Rows[0].Cells[1] && right.CurrentItem == right.Items[0] &&
                right.CurrentColumn == right.Columns[1], "Close returns to the moved parent cell");
            mode = EditMode.Editable;
            copy = true;
            session.Refresh();
            Assert(left.TryReveal(warning) && right.TryReveal(warning), "Reopen nested controls");
            var previous = left.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<FormsGrid>()).Single();
            filter = true;
            session.Refresh();
            Assert(previous.IsDisposed && left.RowCount == 1 && !left.TryReveal(warning) &&
                previous.PasteSelection("123") == PasteResult.Shape && right.TryReveal(warning),
                "Filtered-out table loses access without invalidating the other view");
            mode = EditMode.Hidden;
            session.Refresh();
            Assert(right.Items.Count == 0 && !right.TryReveal(warning), "Hidden parents retain no child output");
            mode = EditMode.Editable;
            filter = false;
            depots.Add(new(3, [new(7, "Cup", 4m, 1)]));
            var added = depots.ByKey(3).Products.ByKey(7).Price;
            session.ValidateWith(_ => [added.Problem("Review depot 3", warning: true)]);
            var review = session.Problems.Single();
            Assert(left.TryReveal(review) && right.TryReveal(review), "Reveal a row added in this session");
            right.UpdateLayout();
            var oldLeft = left.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<FormsGrid>()).Single();
            var oldRight = Child(2);
            session.ValidateWith(_ => []);
            depots.Remove(3);
            depots.Add(new(3, [new(7, "Fork", 9m, 1)]));
            Assert(oldLeft.IsDisposed && !oldRight.IsEnabled && oldLeft.CopySelection() == null &&
                oldRight.CopySelection() == null && oldLeft.PasteSelection("8") == PasteResult.Shape &&
                oldRight.PasteSelection("8") == PasteResult.Shape && !left.TryReveal(review) && !right.TryReveal(review) &&
                depots.ByKey(3).Products.ByKey(7).Price.Value == 9m, "No stale operations after key reuse");
            Console.WriteLine("Windows: nested grids preserve parent identity, permissions and focus");
        }
    }

    private static void Assert(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // The interactive app and the Windows runner exercise the same controls and storage.
    // 実機用画面と自動検査で同じコントロールと保存先を使う。
    private static void LargeShipment(Form? owner)
    {
        var parcels = Shipment.StructureFields.Parcels.Source;
        var large = Shipment.StructureSchema.BeginEdit(new Shipment(new(1, 2),
            [.. Enumerable.Range(1, 10000).Select(i => new Parcel(i, i, 1))], 0m, null));
        var query = large.RowView(f => f.Parcels, r => r.Price.Value, descending: true,
            filter: r => r.Price.Value > 9950, group: r => r.Price.Value > 9975 ? "A" : "B");
        using var nativeTabs = new TabControl();
        nativeTabs.TabPages.Add("Grid");
        nativeTabs.TabPages.Add("Price");
        using var native = FormsGrid.CreateView(large, parcels, [], query);
        nativeTabs.TabPages[0].Controls.Add(native);
        var amount = new NumericUpDown { Maximum = 10000, Value = 10000 };
        nativeTabs.TabPages[1].Controls.Add(amount);
        var windowsTabs = new W.TabControl();
        using var managed = WpfGrid.CreateView(large, parcels, [], query);
        var slider = new W.Slider { Maximum = 10000, Value = 10000 };
        windowsTabs.Items.Add(new W.TabItem { Header = "Grid", Content = managed });
        windowsTabs.Items.Add(new W.TabItem { Header = "Price", Content = slider });
        using var window = new Form { Width = 1120, Height = 580 };
        MonitorDisplay(window, managed, "10,000 parcels · price > 9950");
        var split = new SplitContainer { Dock = DockStyle.Fill, Width = 1100, SplitterDistance = 550 };
        nativeTabs.Dock = native.Dock = DockStyle.Fill;
        amount.AccessibleName = "Parcel 10000 price";
        amount.DecimalPlaces = 2;
        amount.Width = 170;
        AutomationProperties.SetName(slider, amount.AccessibleName);
        slider.IsSnapToTickEnabled = true;
        slider.TickFrequency = 1;
        split.Panel1.Controls.Add(nativeTabs);
        split.Panel2.Controls.Add(new ElementHost { Dock = DockStyle.Fill, Child = windowsTabs });
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var reset = new Button { Text = "Revert", AutoSize = true };
        var save = new Button { Text = "Save temporary file", AutoSize = true };
        var reject = new CheckBox { Text = "Reject save", AutoSize = true };
        var status = new System.Windows.Forms.Label { AutoSize = true };
        var summary = new System.Windows.Forms.Label { AutoSize = true };
        var theme = ThemePicker([native], [managed]);
        using var larger = new Font(native.Font.FontFamily, native.Font.SizeInPoints * 1.5f);
        var scale = TextScale(larger, native, managed, [native], [managed]);
        actions.Controls.AddRange(new Control[] { summary, reset, reject, save, theme, scale, status });
        window.Controls.Add(split);
        window.Controls.Add(actions);
        var folder = Directory.CreateTempSubdirectory("shipment-demo-");
        var store = new ShipmentFile(Path.Combine(folder.FullName, "parcels.json"));
        bool updating = false;
        EditField<decimal> Price() => large.Fields.Parcels.ByKey(10000).Price;
        void Set(decimal next)
        {
            if (!updating && !large.IsSaving && Price().InvalidText == null && Price().Value != next)
                Price().Set(next);
        }
        amount.ValueChanged += (_, _) => Set(amount.Value);
        slider.ValueChanged += (_, _) => Set((decimal)slider.Value);
        void RefreshView()
        {
            updating = true;
            try
            {
                var tracked = Price();
                bool inRange = tracked.Value is >= 0 and <= 10000 && tracked.InvalidText == null;
                amount.Enabled = slider.IsEnabled = inRange && !large.IsSaving;
                if (inRange)
                {
                    amount.Value = tracked.Value;
                    slider.Value = (double)tracked.Value;
                }
                summary.Text = $"Rows: {native.RowCount}. Parcel 10000 price: {tracked.InvalidText ?? tracked.Value.ToString()}.";
                reset.Enabled = !large.IsSaving && (large.HasChanges || large.HasInvalidInput);
                save.Enabled = !large.IsSaving && large.HasChanges && !large.HasInvalidInput && large.Problems.Count == 0;
            }
            finally { updating = false; }
        }
        large.Changed += (_, _) => RefreshView();
        query.Changed += (_, _) => RefreshView();
        RefreshView();
        reset.Click += (_, _) => large.Revert();
        async Task<bool> Save()
        {
            var accepted = await large.CommitAsync((value, token) => reject.Checked
                ? Task.FromResult<Shipment?>(null) : store.SaveAsync(value, token));
            status.Text = accepted ? "Saved until this window closes." : "Not saved. Correct or retry.";
            return accepted;
        }
        save.Click += async (_, _) =>
        {
            try { await Save(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                status.Text = "File unavailable. Retry or revert.";
            }
        };
        window.FormClosing += (_, e) => { if (large.IsSaving) e.Cancel = true; };
        Exception? failure = null;
        if (owner == null)
        {
            window.Shown += async (_, _) =>
            {
                try { await CheckLarge(); }
                catch (Exception error) { failure = error; }
                finally { window.Close(); }
            };
        }
        try { window.ShowDialog(owner); }
        finally { folder.Delete(recursive: true); }
        if (failure != null) throw new InvalidOperationException("Windows shipment check failed.", failure);

        async Task CheckLarge()
        {
            void CheckRows(int count, int firstId) =>
                Assert(native.RowCount == count && managed.Items.Count == count &&
                    query.Rows().First().Key == firstId && native.Rows[0].HeaderCell.Value?.ToString() == "A" &&
                    large.Original.Parcels[^1].Price == 10000m, "Filtered native grids");
            CheckRows(50, 10000);
            double regularSize = managed.FontSize;
            scale.Checked = true;
            Assert(native.Font.SizeInPoints == larger.SizeInPoints && managed.FontSize == regularSize * 1.5,
                "Enlarge both grids without changing the query");
            CheckRows(50, 10000);
            scale.Checked = false;
            nativeTabs.SelectedIndex = 1;
            amount.Value = 1;
            nativeTabs.SelectedIndex = 0;
            CheckRows(49, 9999);
            Assert(slider.Value == 1, "Custom slider follows numeric input");
            windowsTabs.SelectedIndex = 1;
            slider.Value = 2;
            Assert(Price().Value == 2 && amount.Value == 2, "Custom input targets original row");
            slider.Value = 10000;
            windowsTabs.SelectedIndex = 0;
            CheckRows(50, 10000);
            Assert(!large.HasChanges, "Reset by value");
            Console.WriteLine("Windows: 10000 parcels, two tabs, custom controls, filtered views");
            // Anchor by display coordinates. Both edited rows disappear from the query.
            // 表示順で選んだ 2 行とも貼り付け後に表示対象から外れる。
            native.ClearSelection();
            native.Rows[0].Cells[1].Selected = true;
            Assert(native.PasteSelection("12\t3\r\n8\tx") == PasteResult.Invalid && !large.HasChanges,
                "Reject the complete rectangle");
            Assert(native.PasteSelection("12\t3\r\n8\t4") == PasteResult.Applied, "Paste highest prices");
            CheckRows(48, 9998);
            Assert(amount.Value == 12 && slider.Value == 12, "Tracked parcel outside view");
            slider.Value = 13;
            reject.Checked = true;
            Assert(!await Save() && large.HasChanges && Price().Value == 13, "Retain rejected draft");
            theme.SelectedIndex = 1;
            CheckRows(48, 9998);
            Assert(large.HasChanges && Price().Value == 13, "Keep rejected draft through theme switch");
            reject.Checked = false;
            theme.SelectedIndex = 2;
            Assert(await Save() && !large.HasChanges, "Save retry");
            var saved = await store.ReadAsync();
            Assert(saved.Parcels.Length == 10000 && saved.Parcels[^1] == new Parcel(10000, 13, 3) &&
                saved.Parcels[^2] == new Parcel(9999, 8, 4) && saved.Parcels.SequenceEqual(large.Original.Parcels),
                "File order and values");
            amount.Value = 10000;
            large.Revert();
            Assert(!large.HasChanges && amount.Value == 13 && slider.Value == 13 && native.RowCount == 48 &&
                managed.Items.Count == 48, "Revert against file baseline");
            Console.WriteLine("Desktop: filtered paste, other view, reject, retry, reopen file, revert OK");
        }
    }
}
