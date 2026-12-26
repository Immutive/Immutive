using System.Diagnostics;
using System.Globalization;
using System.Windows.Automation;
using System.Windows.Forms.Integration;
using EditingDomain;
using Immutive.StructuralView.Editing;
using FormsGrid = Immutive.StructuralView.WinForms.StructureGrid;
using WpfGrid = Immutive.StructuralView.Wpf.StructureGrid;
using W = System.Windows.Controls;

internal static partial class Program
{
    // CellValueChanged alone cannot distinguish a redundant assignment from no write.
    // 同じ値を書き戻しても CellValueChanged は発生しないため、書き込み自体を数える。
    private sealed class CountingCell : DataGridViewTextBoxCell
    {
        internal int Writes { get; private set; }

        protected override bool SetValue(int rowIndex, object? value)
        {
            Writes++;
            return base.SetValue(rowIndex, value);
        }
    }

    private static void CheckGridWrites()
    {
        var session = Shipment.StructureSchema.BeginEdit(new Shipment(new(1, 2),
            [new(7, 5m, 1), new(8, 6m, 1), new(9, 7m, 1)], 0m, null));
        var parcels = Shipment.StructureFields.Parcels;
        var first = session.Fields.Parcels.ByKey(7).Quantity;
        var problem = session.Fields.Parcels.ByKey(8).Price.Problem("Review price");
        session.ValidateWith(_ => first.Value == 2 ? [problem] : []);
        EditAccess Access(EditMember member) => member.Address == problem.Target && first.Value == 2
            ? new(EditMode.ReadOnly, AllowCopy: false) : new(EditMode.Editable);
        int visits = 0, sources = 0;
        var view = session.RowView(f => { sources++; return f.Parcels; }, filter: _ => { visits++; return true; });
        using var grid = FormsGrid.CreateView(session, parcels.Source, [], view, Access, CultureInfo.InvariantCulture);
        var unchanged = new CountingCell { Value = grid[1, 2].Value };
        grid[1, 2] = unchanged;
        session.Refresh();
        int writes = unchanged.Writes;
        sources = visits = 0;
        first.Set(2);
        Assert(sources == 1, "Use the verified table for the query instead of resolving it again");
        Assert(visits == 3 && Equals(grid[2, 0].Value, "2") && Equals(grid[3, 0].Value, "10"),
            "Recheck the entire host filter and update quantity and total");
        Assert(grid[1, 1].ReadOnly && grid[1, 1].ErrorText == problem.Message && grid.TryReveal(problem),
            "Another row can gain a diagnostic and lose write access without changing its text");
        grid.ClearSelection();
        grid[1, 1].Selected = true;
        Assert(grid.CopySelection() == null, "The other row also lost copy access");
        first.Revert();
        Assert(!grid[1, 1].ReadOnly && grid[1, 1].ErrorText.Length == 0 && !grid.TryReveal(problem) &&
            grid.CopySelection() == "6", "Revert restores permissions and clears stale diagnostics");
        Assert(grid[1, 2] == unchanged && unchanged.Writes == writes,
            "Do not write to an unchanged row when another row is edited or reverted");
        unchanged.Value = "stale";
        session.Refresh();
        Assert(Equals(unchanged.Value, "7"), "Refresh repairs a native edit outside the draft");

        // A host event can also change another row during rendering, without touching the draft.
        // 表の更新中にアプリが別の行を上書きしても、次の同期で下書きに戻す。
        bool overwritten = false;
        grid.CellValueChanged += (_, e) =>
        {
            if (overwritten || e.ColumnIndex != 2 || e.RowIndex != 0) return;
            overwritten = true;
            grid[1, 2].Value = "stale";
        };
        first.Set(2);
        session.Refresh();
        Assert(overwritten && Equals(grid[1, 2].Value, "7"), "Repair a value overwritten during a different cell's update");

        var replacement = new DataGridViewTextBoxCell { Value = "stale" };
        grid[1, 2] = replacement;
        session.Refresh();
        Assert(Equals(replacement.Value, "7"), "Repair a prepopulated replacement cell");
        replacement.ReadOnly = true;
        session.Refresh();
        Assert(!replacement.ReadOnly, "Restore edit access even when text matches");
        replacement.ErrorText = "stale";
        session.Refresh();
        Assert(replacement.ErrorText.Length == 0, "Clear a stale error even when text matches");
        replacement.ToolTipText = "stale";
        session.Refresh();
        Assert(replacement.ToolTipText.Length == 0, "Clear a stale hint even when text matches");

        first.Revert();
        session.EnableHistory(4);
        // Added rows use draft-local identities. Their display rank must never become the edit target.
        // 追加行の並べ替え・抽出後も、表示位置ではなく下書き内の同じ行を編集する。
        session.Fields.Parcels.Add(new(10, 8m, 1));
        session.Fields.Parcels.Add(new(11, 9m, 1));
        string price = session.FieldId(parcels.All().Price);
        view.Sort(price, true);
        Assert(view.Filter(price, ">=8") && grid.RowCount == 2 && Equals(grid[0, 1].Value, "10"),
            "Filter and sort include both additions");
        grid.ClearSelection();
        grid[1, 1].Selected = true;
        Assert(grid.PasteSelection("10") == PasteResult.Applied &&
            session.Fields.Parcels.ByKey(10).Price.Value == 10m &&
            session.Fields.Parcels.ByKey(11).Price.Value == 9m &&
            session.Fields.Parcels.Keys().SequenceEqual([7, 8, 9, 10, 11]) &&
            Equals(grid[0, 0].Value, "10") && grid.CopySelection() == "10",
            "Paste into the selected added row and follow it when its rank changes");
        Assert(session.Undo() && Equals(grid[0, 1].Value, "10") && grid.CopySelection() == "8",
            "Undo restores values and selection on the same added row");
    }

    private static void MeasureGridChange(int count)
    {
        Console.WriteLine($"Grid changes: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, {count} rows");
        var culture = CultureInfo.InvariantCulture;
        var session = Shipment.StructureSchema.BeginEdit(new Shipment(new(1, 2),
            [.. Enumerable.Range(1, count).Select(i => new Parcel(i, i, 1))], 0m, null));
        var parcels = Shipment.StructureFields.Parcels;
        var target = session.Fields.Parcels.ByKey(count);
        var problem = target.Quantity.Problem("Review quantity");
        session.ValidateWith(_ => [problem]);
        string price = session.FieldId(parcels.All().Price);
        string condition = ">" + (count / 2).ToString(culture);
        static EditAccess Access(EditMember _) => new(EditMode.Editable);
        int leftVisits = 0, rightVisits = 0;
        var left = session.RowView(f => f.Parcels, filter: _ => { leftVisits++; return true; });
        var right = session.RowView(f => f.Parcels, filter: _ => { rightVisits++; return true; });
        foreach (var view in new[] { left, right })
        {
            view.Sort(price, true);
            Assert(view.Filter(price, condition), "Price filter");
        }

        // Bracket each synchronous subscriber. The first grid may also pay for shared validation.
        // 同期通知の購読順に境界を置く。先に更新する表には共有の検証時間が含まれ得る。
        long notified = 0, formsDone = 0, wpfDone = 0;
        int notifications = 0;
        using var window = new Form { ClientSize = new Size(920, 230), ShowInTaskbar = false };
        session.Changed += (_, _) => { notifications++; notified = Stopwatch.GetTimestamp(); };
        using var native = FormsGrid.CreateView(session, parcels.Source, [], left, Access, culture);
        session.Changed += (_, _) => formsDone = Stopwatch.GetTimestamp();
        using var managed = WpfGrid.CreateView(session, parcels.Source, [], right, Access, culture);
        session.Changed += (_, _) => wpfDone = Stopwatch.GetTimestamp();
        native.Dock = DockStyle.Fill;
        window.Controls.Add(native);
        window.Controls.Add(new ElementHost { Dock = DockStyle.Right, Width = 460, Child = managed });
        window.Show();
        void Idle() => managed.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Idle();
        int paints = 0;
        native.CellPainting += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex >= 0) paints++; };
        static double Ms(long start, long end) => Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;

        void Change(string name, int row, Action edit)
        {
            native.ClearSelection();
            managed.SelectedCells.Clear();
            native[0, row].Selected = true;
            managed.SelectedCells.Add(new W.DataGridCellInfo(managed.Items[row], managed.Columns[0]));
            Idle();
            string key = count.ToString(culture);
            Assert(native.CopySelection() == key && managed.CopySelection() == key, "Select the target ID before editing");
            notified = formsDone = wpfDone = 0;
            notifications = leftVisits = rightVisits = 0;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            edit();
            long changed = Stopwatch.GetTimestamp();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            int formsRows = leftVisits, wpfRows = rightVisits;
            paints = 0;
            native.Refresh();
            long refreshed = Stopwatch.GetTimestamp();
            int refreshedCells = paints;
            managed.UpdateLayout();
            long laidOut = Stopwatch.GetTimestamp();
            Idle();
            long idle = Stopwatch.GetTimestamp();
            Assert(notifications == 1 && start <= notified && notified <= formsDone && formsDone <= wpfDone && wpfDone <= changed,
                "Expected one synchronous change in subscription order");
            Console.WriteLine($"Grid {count} {name}: visits WinForms={formsRows} WPF={wpfRows}, " +
                $"Set={Ms(start, changed):F2} ms / {bytes} B on UI thread " +
                $"(WinForms={Ms(notified, formsDone):F2}, WPF={Ms(formsDone, wpfDone):F2}), " +
                $"Refresh={Ms(changed, refreshed):F2} ms ({refreshedCells} cell paints), " +
                $"UpdateLayout={Ms(refreshed, laidOut):F2} ms, to idle={Ms(laidOut, idle):F2} ms");
        }

        void CheckTarget(int row, decimal total, params int[] first)
        {
            Assert(session.Fields.Parcels.Keys().SequenceEqual(Enumerable.Range(1, count)), "Storage order is unchanged");
            string? key = row < 0 ? null : count.ToString(culture);
            Assert(native.CopySelection() == key && managed.CopySelection() == key, "Selection follows the key or clears");
            int expected = count / 2 - (row < 0 ? 1 : 0);
            Assert(native.RowCount == expected && managed.Items.Count == expected, "Filtered row count");
            for (int i = 0; i < first.Length; i++)
            {
                string id = first[i].ToString(culture);
                Assert(Equals(native[0, i].Value, id) &&
                    managed.Columns[0].GetCellContent(managed.Items[i]) is W.TextBlock block && block.Text == id,
                    $"Expected ID {id} at row {i}");
            }
            Assert(native.TryReveal(problem) == (row >= 0) && managed.TryReveal(problem) == (row >= 0),
                "Only a visible target can receive diagnostic focus");
            if (row < 0) return;
            Idle();
            Assert(native.CurrentCell == native[2, row] && native[2, row].ErrorText == problem.Message &&
                managed.CurrentItem == managed.Items[row] && managed.CurrentColumn == managed.Columns[2] &&
                managed.Columns[2].GetCellContent(managed.Items[row])?.Parent is W.DataGridCell cell &&
                AutomationProperties.GetHelpText(cell).Contains(problem.Message), "Diagnostic follows the quantity cell");
            Assert(decimal.Parse((string)native[3, row].Value!, culture) == total &&
                managed.Columns[3].GetCellContent(managed.Items[row]) is W.TextBlock amount &&
                decimal.Parse(amount.Text, culture) == total, "Computed total follows the edited row");
        }

        Change("quantity", 0, () => target.Quantity.Set(2));
        CheckTarget(0, count * 2, count, count - 1, count - 2);
        Change("price/reorder", 0, () => target.Price.Set(count - 1.5m));
        CheckTarget(1, count * 2 - 3, count - 1, count, count - 2);

        // Repeat the projection on the same draft without subscribers. These times are not additive.
        // 同じ下書きで表から独立して再評価する。各条件の時間は同期更新に加算しない。
        foreach (bool filter in new[] { false, true })
        foreach (bool sort in new[] { false, true })
        {
            int visits = 0;
            var query = session.RowView(f => f.Parcels, filter: _ => { visits++; return true; });
            if (sort) query.Sort(price, true);
            if (filter) Assert(query.Filter(price, condition), "Standalone filter");
            var rows = session.Fields.Parcels;
            _ = query.Project(rows, Access, culture: culture);
            visits = 0;
            long start = Stopwatch.GetTimestamp();
            var result = query.Project(rows, Access, culture: culture)!;
            double ms = Ms(start, Stopwatch.GetTimestamp());
            var expected = Enumerable.Range(1, count).Where(i => !filter || i > count / 2);
            if (sort) expected = expected.OrderByDescending(i => i == count ? count - 1.5m : i);
            Assert(result.Select(x => x.Key).SequenceEqual(expected), "Standalone projection order");
            Console.WriteLine($"Project {count} sort={sort} filter={filter}: {visits} visits, {result.Count} rows, {ms:F2} ms");
        }
        Change("price/exclude", 1, () => target.Price.Set(count / 2));
        CheckTarget(-1, 0, count - 1, count - 2, count - 3);
    }
}
