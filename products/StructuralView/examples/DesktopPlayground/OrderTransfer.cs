using System.Globalization;
using System.Windows.Forms.Integration;
using EditingDomain;
using Immutive.StructuralView.Editing;
using FormsGrid = Immutive.StructuralView.WinForms.StructureGrid;
using WpfGrid = Immutive.StructuralView.Wpf.StructureGrid;
using W = System.Windows.Controls;

internal static partial class Program
{
    private static void CheckOrderTransfer(bool clipboard)
    {
        // The left grid is in price order. The right one keeps the original order.
        // 左の注文表だけを単価順にする。右側と保存対象は元の並びを維持する。
        var session = Deliveries.StructureSchema.BeginEdit(new Deliveries(
            [new(7, 1, new("Tokyo", "HQ", 2), 10m), new(8, 2, new("Osaka", "West", 3), 20m)]));
        session.EnableHistory(8);
        var orders = Deliveries.StructureFields.Orders;
        var address = orders.All().ShipTo;
        var summary = session.GroupColumn(address.Source, text => text(address.City) + " · " + text(address.Site));
        var view = session.RowView(f => f.Orders);
        string secondTarget = session.Fields.Orders.ByKey(7).Quantity.Problem("Quantity").Target;
        bool locked = false;
        EditAccess Policy(EditMember member) => locked && member.Address == secondTarget
            ? new(EditMode.ReadOnly, AllowCopy: false) : new(EditMode.Editable);

        using var left = FormsGrid.CreateView(session, orders.Source, [summary], view, Policy, CultureInfo.InvariantCulture);
        using var right = WpfGrid.CreateWithGroups(session, orders.Source, [summary], Policy, CultureInfo.InvariantCulture);
        using var window = new Form { ClientSize = new Size(1100, 220), ShowInTaskbar = false };
        left.Dock = DockStyle.Fill;
        window.Controls.Add(left);
        window.Controls.Add(new ElementHost { Child = right, Dock = DockStyle.Right, Width = 540 });
        window.Show();

        DataGridViewColumn Column(string name) => left.Columns.Cast<DataGridViewColumn>().Single(c => c.HeaderText == name);
        var price = Column("Price");
        var quantity = Column("Quantity");
        var id = Column("Id");
        void HeaderCommand(DataGridViewColumn column, string command)
        {
            var menu = column.HeaderCell.ContextMenuStrip!;
            menu.Show(left, new Point(1, left.ColumnHeadersHeight));
            try { menu.Items[command]!.PerformClick(); }
            finally { menu.Close(); }
        }
        HeaderCommand(price, "Descending");
        string? name = price.HeaderCell.AccessibilityObject.Name;
        Assert(view.SortPriority(session.FieldId(orders.All().Price)) == -1,
            $"Price did not sort descending, heading '{price.HeaderText}'");
        Assert(name != null && name.Contains("Descending") && name.Contains('1'),
            $"Price heading '{price.HeaderText}' has accessible name '{name}'");
        int before = quantity.DisplayIndex;
        HeaderCommand(quantity, "MoveLeft");
        Assert(quantity.DisplayIndex == before - 1,
            $"Quantity moved from {before} to {quantity.DisplayIndex}, ID at {id.DisplayIndex}");
        Assert(!session.HasChanges && !session.CanUndo,
            $"View operations affected the draft, changes {session.HasChanges}, undo {session.CanUndo}");

        void SelectTarget()
        {
            left.CurrentCell = left[quantity.Index, 0];
            left.ClearSelection();
            left.CurrentCell!.Selected = true;
        }
        void Paste(string text)
        {
            SelectTarget();
            if (!clipboard)
            {
                Assert(left.PasteSelection(text) == PasteResult.Applied, "Apply the Excel text block");
                return;
            }
            System.Windows.Clipboard.SetText(text);
            left.ContextMenuStrip!.Items["Paste"]!.PerformClick();
        }
        void Check(int osaka, int tokyo)
        {
            right.UpdateLayout();
            right.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            string? Read(int row, string field) =>
                (right.Columns.Single(c => Equals(c.Header, field)).GetCellContent(right.Items[row]) as W.TextBlock)?.Text;
            Assert(Equals(left[id.Index, 0].Value, "8") && Equals(left[id.Index, 1].Value, "7") &&
                Equals(left[quantity.Index, 0].Value, osaka.ToString(CultureInfo.InvariantCulture)) &&
                Equals(left[quantity.Index, 1].Value, tokyo.ToString(CultureInfo.InvariantCulture)) &&
                Read(0, "Id") == "7" && Read(0, "Quantity") == tokyo.ToString(CultureInfo.InvariantCulture) &&
                Read(1, "Id") == "8" && Read(1, "Quantity") == osaka.ToString(CultureInfo.InvariantCulture) &&
                session.Fields.Orders.ByKey(8).Quantity.Value == osaka && session.Fields.Orders.ByKey(7).Quantity.Value == tokyo &&
                session.Original.Orders is [{ Id: 7, Quantity: 1 }, { Id: 8, Quantity: 2 }] && !session.HasInvalidInput,
                $"Keep both views bound to Tokyo 7 = {tokyo} and Osaka 8 = {osaka}");
        }

        Check(2, 1);
        Paste("3\r\n4\r\n");
        Check(3, 4);
        SelectTarget();
        Assert(left.PasteSelection("5\r\nbad\r\n") == PasteResult.Invalid &&
            left.PasteSelection("5\r\n6\r\n7\r\n") == PasteResult.Shape, "Reject invalid or excess rows");
        Check(3, 4);
        locked = true;
        session.Refresh();
        SelectTarget();
        Assert(left.PasteSelection("5\r\n6\r\n") == PasteResult.Denied, "Reject the entire block when Tokyo is locked");
        left[quantity.Index, 1].Selected = true;
        Assert(left.CopySelection() == null, "Never copy the protected quantity");
        Check(3, 4);
        locked = false;
        session.Refresh();
        Assert(session.Undo() && !session.HasChanges && !session.CanUndo, "Failed transfers add no history");
        Check(2, 1);
        Assert(session.Redo(), "Redo both quantities together");
        Check(3, 4);
        Paste("2\r\n1\r\n");
        Check(2, 1);
        Assert(!session.HasChanges, "Restoring the quantities clears the draft");
        Console.WriteLine($"Windows orders: price descending, moved quantity, CRLF paste, protected rows and undo (OS clipboard: {clipboard})");
    }
}
