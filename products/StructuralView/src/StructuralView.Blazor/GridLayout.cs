using System.Text.Json.Serialization;
using Immutive.StructuralView.Editing;
using Immutive.StructuralView.Inputs;

namespace Immutive.StructuralView.Blazor;

// Only declared placements and accepted header inputs cross the host boundary.
// Do not serialize Items, bindings, row addresses, group paths or computed values.
internal sealed record GridLayout(int Version, string Schema, string Table, GridColumn[] Columns);
internal sealed record GridColumn(string Id, string Type, GridPosition? Layout, int Sort, int Group, GridFilter? Filter);
internal sealed record GridPosition(string[] Bands, int? Width, bool Hidden, bool Pinned);
internal sealed record GridFilter(string Culture, string Text, string?[] Values);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false,
    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true)]
[JsonSerializable(typeof(GridLayout))]
internal partial class GridLayoutJson : JsonSerializerContext;

// Collect storage types only for an explicit save or restore. Converted inputs
// can use different display units while their filters still operate on storage.
internal sealed class GridLayoutTarget(EditRowView view)
{
    internal EditRowView View => view;
    internal EditMember? Table { get; set; }
    internal Dictionary<string, string> Types { get; } = [];
    internal HashSet<string> Failed { get; } = [];

    internal void Record<V>(string id, string? address, bool failed = false)
    {
        if (address == null || Table?.Address != address) return;
        if (!Types.ContainsKey(id))
            Types[id] = Scalar<V>.Type.FullName + (Nullable.GetUnderlyingType(typeof(V)) == null ? "" : "?");
        if (failed) Failed.Add(id);
    }
}
