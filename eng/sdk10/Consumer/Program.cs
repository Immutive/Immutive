using OrderExample;

var order = new Order(new(1200m), [new(8, 25m, 1), new(7, 50m, 2)]);
var selected = Order.StructureView.Select(Order.Fields.Lines.ByKey(7).UnitPrice);
if (selected.Read(order).Values.Single().Value is not 50m)
    throw new InvalidOperationException("明細 7 の単価が一致しません。");
