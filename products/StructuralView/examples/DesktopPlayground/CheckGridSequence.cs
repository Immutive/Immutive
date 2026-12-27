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
    private static void CheckGridSequence()
    {
        var session = Shipment.StructureSchema.BeginEdit(new Shipment(new(1, 2),
            [new(7, 5m, 1), new(8, 6m, 1), new(9, 7m, 1)], 0m, null));
        session.EnableHistory(12);
        var source = Shipment.StructureFields.Parcels;
        var problem = session.Fields.Parcels.ByKey(8).Price.Problem("Review the combined quantity");
        bool available = true;
        int Total() => session.Fields.Parcels.Keys().Sum(key => session.Fields.Parcels.ByKey(key).Quantity.Value);
        session.ValidateWith(_ => Total() > 3 ? [problem] : []);
        EditAccess Access(EditMember member) => member.Address != problem.Target ? new(EditMode.Editable)
            : !available ? new(EditMode.Disabled, AllowCopy: false)
            : new(Total() > 3 ? EditMode.ReadOnly : EditMode.Editable);

        // A change to row 7 changes row 9's membership and row 8's permissions/diagnostic.
        // 行7だけの変更が、行9の抽出と行8の権限・診断を変える。各表の順序も異なる。
        var descending = session.RowView(f => f.Parcels, orderBy: r => r.Price.Value, descending: true,
            filter: r => r.Id != 9 || available && session.Fields.Parcels.ByKey(7).Quantity.Value >= 2);
        var storage = session.RowView(f => f.Parcels,
            filter: r => r.Id != 9 || available && session.Fields.Parcels.ByKey(7).Quantity.Value >= 2);
        using var left = FormsGrid.CreateView(session, source.Source, [], descending, Access, CultureInfo.InvariantCulture);
        using var right = WpfGrid.CreateView(session, source.Source, [], storage, Access, CultureInfo.InvariantCulture);
        using var window = new Form { ClientSize = new Size(920, 240), ShowInTaskbar = false };
        left.Dock = DockStyle.Fill;
        window.Controls.Add(left);
        window.Controls.Add(new ElementHost { Dock = DockStyle.Right, Width = 460, Child = right });
        window.Show();

        void Arrange()
        {
            right.UpdateLayout();
            right.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        string? Text(int row, int column) =>
            (right.Columns[column].GetCellContent(right.Items[row]) as W.TextBlock)?.Text;
        int LeftRow(int key) => Enumerable.Range(0, left.RowCount)
            .Single(row => Equals(left[0, row].Value, key.ToString(CultureInfo.InvariantCulture)));
        int RightRow(int key) => Enumerable.Range(0, right.Items.Count)
            .Single(row => Text(row, 0) == key.ToString(CultureInfo.InvariantCulture));
        void Select(int key, int column)
        {
            Arrange();
            left.ClearSelection();
            right.SelectedCells.Clear();
            left.CurrentCell = left[column, LeftRow(key)];
            left.CurrentCell.Selected = true;
            right.CurrentCell = new W.DataGridCellInfo(right.Items[RightRow(key)], right.Columns[column]);
            right.SelectedCells.Add(right.CurrentCell);
        }
        void Check(string step, int[] saved, int[] forms, int[] wpf, int quantity, bool invalid)
        {
            Arrange();
            Assert(session.Fields.Parcels.Keys().SequenceEqual(saved), step + ": storage order");
            Assert(left.RowCount == forms.Length && right.Items.Count == wpf.Length, step + ": row counts");
            for (int row = 0; row < forms.Length; row++)
                Assert(Enumerable.Range(0, 4).All(column => Equals(left[column, row].Value,
                    Expected(forms[row], column, quantity))), step + ": WinForms values");
            for (int row = 0; row < wpf.Length; row++)
                Assert(Enumerable.Range(0, 4).All(column => Text(row, column) ==
                    Expected(wpf[row], column, quantity)), step + ": WPF values");
            Assert(session.Problems.Count == (invalid ? 1 : 0) &&
                left[1, LeftRow(8)].ErrorText == (invalid ? problem.Message : ""), step + ": diagnostics");
            Assert(right.Columns[1].GetCellContent(right.Items[RightRow(8)])?.Parent is W.DataGridCell cell &&
                AutomationProperties.GetHelpText(cell).Contains(problem.Message) == invalid &&
                cell.IsEnabled == available, step + ": WPF diagnostic and access state");
        }
        static string Expected(int key, int column, int quantity)
        {
            int count = key == 7 ? quantity : 1;
            int price = key - 2;
            return (column switch { 0 => key, 1 => price, 2 => count, _ => price * count })
                .ToString(CultureInfo.InvariantCulture);
        }
        void Reveal(bool expected)
        {
            var beforeLeft = left.CurrentCell;
            var beforeRight = right.CurrentCell;
            Assert(left.TryReveal(problem) == expected && right.TryReveal(problem) == expected,
                "Only a current accessible diagnostic can receive focus");
            if (!expected)
            {
                Assert(left.CurrentCell == beforeLeft && right.CurrentCell.Equals(beforeRight),
                    "A rejected diagnostic does not move focus to another cell");
                return;
            }
            Arrange();
            Assert(left.CurrentCell == left[1, LeftRow(8)] &&
                right.CurrentItem == right.Items[RightRow(8)] && right.CurrentColumn == right.Columns[1],
                "The diagnostic follows row 8 independently in both views");
        }

        Check("initial", [7, 8, 9], [8, 7], [7, 8], 1, false);
        Select(8, 1);
        session.Fields.Parcels.ByKey(7).Quantity.Set(2);
        Check("other row changed", [7, 8, 9], [9, 8, 7], [7, 8, 9], 2, true);
        Assert(left.CopySelection() == "6" && right.CopySelection() == "6", "Selection follows the unchanged row");
        Reveal(true);
        Select(8, 1);
        Assert(left.PasteSelection("99") == PasteResult.Denied && right.PasteSelection("99") == PasteResult.Denied &&
            session.Fields.Parcels.ByKey(8).Price.Value == 6m, "Both views reject another row's newly protected cell");

        Select(9, 0);
        available = false;
        session.Refresh();
        Check("external restriction", [7, 8, 9], [8, 7], [7, 8], 2, true);
        Assert(left.CopySelection() == null && right.CopySelection() == null,
            "An externally excluded selection cannot fall onto the next row");
        Reveal(false);
        Select(8, 1);
        Assert(left.CopySelection() == null && right.CopySelection() == null &&
            left.PasteSelection("99") == PasteResult.Denied && right.PasteSelection("99") == PasteResult.Denied,
            "External restrictions revoke copy and paste in both views");
        available = true;
        session.Refresh();
        Check("external recovery", [7, 8, 9], [9, 8, 7], [7, 8, 9], 2, true);
        Reveal(true);

        Select(8, 1);
        session.Fields.Parcels.Move(9, 0);
        Check("move", [9, 7, 8], [9, 8, 7], [9, 7, 8], 2, true);
        Assert(left.CopySelection() == "6" && right.CopySelection() == "6", "Move retains selection in different view orders");
        Reveal(true);
        session.Fields.Parcels.Add(new(10, 8m, 1));
        Check("add", [9, 7, 8, 10], [10, 9, 8, 7], [9, 7, 8, 10], 2, true);
        Select(10, 0);
        session.Fields.Parcels.Remove(10);
        Check("remove selection", [9, 7, 8], [9, 8, 7], [9, 7, 8], 2, true);
        Assert(left.CopySelection() == null && right.CopySelection() == null, "Removed selection cannot target a neighbour");
        session.Fields.Parcels.Remove(9);
        Check("remove contribution", [7, 8], [8, 7], [7, 8], 2, false);
        Reveal(false);
        Assert(!left[1, LeftRow(8)].ReadOnly, "Removing another row restores edit access");
        Assert(session.Undo(), "Undo the removed contribution");
        Check("undo removal", [9, 7, 8], [9, 8, 7], [9, 7, 8], 2, true);
        Reveal(true);
        Assert(session.Redo(), "Redo removal");
        Check("redo removal", [7, 8], [8, 7], [7, 8], 2, false);
        Reveal(false);
        session.Revert();
        Check("revert", [7, 8, 9], [8, 7], [7, 8], 1, false);
        Reveal(false);

        var failure = new InvalidOperationException("Abort changes");
        try
        {
            session.Batch(fields =>
            {
                fields.Parcels.ByKey(7).Quantity.Set(3);
                fields.Parcels.Remove(8);
                throw failure;
            });
            throw new InvalidOperationException("Batch swallowed an exception");
        }
        catch (InvalidOperationException e) when (e == failure) { }
        Check("rollback", [7, 8, 9], [8, 7], [7, 8], 1, false);
        Assert(!session.HasPendingChanges, "Failed batch leaves no pending edit");

        // Replay the same commands on a plain list. Recompute both projections from scratch after every step.
        // 同じ操作を独立した一覧に適用し、毎回全行から両方の表示順と合計の判定を求め直す。
        var random = new Random(711);
        var order = new List<int> { 7, 8, 9 };
        int quantity = 1;
        for (int step = 0; step < 24; step++)
        {
            switch (random.Next(3))
            {
                case 0:
                    quantity = random.Next(1, 4);
                    session.Fields.Parcels.ByKey(7).Quantity.Set(quantity);
                    break;
                case 1:
                    int key = random.Next(7, 10), index = random.Next(3);
                    order.Remove(key);
                    order.Insert(index, key);
                    session.Fields.Parcels.Move(key, index);
                    break;
                default:
                    available = !available;
                    session.Refresh();
                    break;
            }
            int[] visible = [.. order.Where(id => id != 9 || available && quantity >= 2)];
            Check($"seed 711 step {step}", [.. order], [.. visible.OrderDescending()], visible, quantity, quantity + 2 > 3);
            Reveal(available && quantity > 1);
        }
        available = true;
        session.Revert();
        session.Fields.Parcels.Move(9, 0);
        Assert(session.CommitAsync((value, _) => Task.FromResult<Shipment?>(value)).GetAwaiter().GetResult() &&
            session.Original.Parcels.Select(p => p.Id).SequenceEqual([9, 7, 8]) && !session.HasPendingChanges,
            "The saved shipment includes filtered rows in draft order");
        Check("accepted", [9, 7, 8], [8, 7], [7, 8], 1, false);
        Console.WriteLine("Desktop grid sequence: cross-row dependencies, external refresh, distinct views and structural edits");
    }
}
