using System.Collections.Immutable;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;
using W = System.Windows.Controls;

// <snippet desktopAddress>
[GenerateStructureSchema("orders"), GenerateStructureEdits]
public sealed record Orders(ImmutableArray<Order> Rows);
public sealed record Order([property: StructureSchemaKey] int Id, Address ShipTo);
public sealed record Address(string City, string Site);
// </snippet>

internal static class Addresses
{
    internal static void Check()
    {
        // <snippet desktopSummary>
        var orders = new Orders([new(1, new("Tokyo", "HQ")), new(2, new("Kyoto", "Branch"))]);
        var session = Orders.StructureSchema.BeginEdit(orders);
        var rows = Orders.StructureFields.Rows;
        var address = rows.All().ShipTo;
        var column = session.GroupColumn(address.Source,
            text => text(address.City) + (text(address.Site) is { } site ? " · " + site : ""));

        var siteId = session.FieldId(address.Site);
        EditAccess Policy(EditMember member) => member.Id == siteId
            ? new(EditMode.ReadOnly, AllowCopy: false)
            : new(EditMode.Editable);
        // </snippet>

        // <snippet winformsGroup>
        using var forms = Immutive.StructuralView.WinForms.StructureGrid.CreateWithGroups(
            session, rows.Source, [column], Policy);
        // </snippet>
        // <snippet wpfGroup>
        using var wpf = Immutive.StructuralView.Wpf.StructureGrid.CreateWithGroups(
            session, rows.Source, [column], Policy);
        // </snippet>

        int index = forms.Columns.OfType<DataGridViewButtonColumn>().Single().Index;
        var summary = forms[index, 0].Value?.ToString() ?? "";
        if (!summary.Contains("Tokyo") || summary.Contains("HQ"))
            throw new InvalidOperationException("The summary should contain only copyable fields.");

        // <snippet desktopCity>
        var view = session.RowView(f => f.Rows, filter: row => row.ShipTo.City.Value == "Kyoto");
        // </snippet>
        // <snippet winformsCity>
        using var byCity = Immutive.StructuralView.WinForms.StructureGrid.CreateView(
            session, rows.Source, [column], view, Policy);
        // </snippet>
        // <snippet wpfCity>
        using var byCityWpf = Immutive.StructuralView.Wpf.StructureGrid.CreateView(
            session, rows.Source, [column], view, Policy);
        // </snippet>
        if (forms.RowCount != 2 || wpf.Items.Count != 2 || byCity.RowCount != 1 || byCityWpf.Items.Count != 1
            || byCityWpf.Columns.Count != wpf.Columns.Count
            || byCity[index, 0].Value is not string city || !city.Contains("Kyoto") || city.Contains("Branch"))
            throw new InvalidOperationException("Filtering keeps the address column and its copy policy.");

        forms.CurrentCell = forms[index, 0];
        wpf.Measure(new System.Windows.Size(640, 160));
        wpf.Arrange(new System.Windows.Rect(0, 0, 640, 160));
        wpf.UpdateLayout();
        wpf.CurrentCell = new W.DataGridCellInfo(wpf.Items[0], wpf.Columns[index]);
        if (forms.OpenCurrentGroup() == null || wpf.OpenCurrentGroup() == null)
            throw new InvalidOperationException("Both grids should open the address details.");
    }
}
