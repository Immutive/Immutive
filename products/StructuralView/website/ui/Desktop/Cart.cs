// <snippet desktopModel>
using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Immutive.StructuralView;

[GenerateStructureSchema("cart"), GenerateStructureEdits]
public sealed record Cart(bool Express, ImmutableArray<Item> Items);

public sealed record Item(
    [property: StructureSchemaKey] int Id,
    string Name,
    [property: Range(1, 99, ErrorMessage = "Enter 1 to 99.")] int Quantity);
// </snippet>
