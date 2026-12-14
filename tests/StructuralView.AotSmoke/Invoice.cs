using Immutive.StructuralView;

[GenerateStructureView("aot-invoice")]
internal sealed record AotInvoice(IReadOnlyList<AotLine> Lines);
internal sealed record AotLine(int Id, double Price);
