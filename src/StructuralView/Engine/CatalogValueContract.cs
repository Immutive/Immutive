using System.Collections.Immutable;

namespace Immutive.StructuralView.Engine;

// Stable contract identifiers for a declared variant are supplied by
// the owner of the logical schema; this does not infer semantic equivalence.
internal sealed record CatalogValueContract
{
    internal string Id {get;}
    // Nullability of the basic value and of the containing storage are
    // distinct for explicit value variants. For an ordinary scalar they coincide.
    internal bool Nullable {get;}
    internal bool StorageNullable {get;}
    internal string? MeaningId {get;}
    internal string? UnitId {get;}
    // Null means undeclared, not necessarily the default comparer.
    internal string? ComparisonId
    {
        get;
        init
        {
            if (value is not null) ArgumentException.ThrowIfNullOrWhiteSpace(value);
            field = value;
        }
    }
    // Stable semantic IDs describe allowed value cases and their payload
    // contracts, not CLR subtype names or presentation labels.
    internal ResultArray<string> VariantContracts {get;}
    internal CatalogValueContract(string id,bool nullable,IEnumerable<string>? variantContracts=null,bool? storageNullable=null,string? meaningId=null,string? unitId=null,string? comparisonId=null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id=id;
        Nullable=nullable;
        StorageNullable=storageNullable??nullable;
        if(meaningId is not null)ArgumentException.ThrowIfNullOrWhiteSpace(meaningId);
        if(unitId is not null)ArgumentException.ThrowIfNullOrWhiteSpace(unitId);
        MeaningId=meaningId;
        UnitId=unitId;
        ComparisonId=comparisonId;
        var variants=(variantContracts??["value-v1"]).ToImmutableArray();
        if(variants.IsEmpty)throw new ArgumentException("At least one value variant is required.",nameof(variantContracts));
        foreach(var variant in variants)ArgumentException.ThrowIfNullOrWhiteSpace(variant,nameof(variantContracts));
        if(variants.Distinct(StringComparer.Ordinal).Count()!=variants.Length)
            throw new ArgumentException("Duplicate value variant contract.",nameof(variantContracts));
        // Set semantics and value equality independent of registration order.
        VariantContracts=new(variants.Sort(StringComparer.Ordinal));
    }
}
