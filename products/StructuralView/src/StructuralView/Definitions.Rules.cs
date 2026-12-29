using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

// A rule names a logical definition path, never a concrete element key or input.
// Typed binders only configure the existing catalog and presentation engine.
internal abstract record DefinitionFieldRule
{
    internal required DefinitionPath Path { get; init; }
    internal StructureFieldContract? Contract { get; init; }
    internal bool FromBuilder { get; init; }
    internal E.CatalogVariantDescriptor? Variant { get; init; }
    internal abstract Type ValueType { get; }
    internal abstract bool HasFormat { get; }
    internal abstract DefinitionFieldRule At(DefinitionPath path);
    internal abstract bool HasSameComparer(DefinitionFieldRule? other);
    internal abstract E.FieldCatalog<T> Configure<T>(E.FieldCatalog<T> catalog, E.FieldReference reference);
    internal abstract E.FieldFormat? CreateFormat(E.FieldReference reference);
}

internal sealed record DefinitionFieldRule<TValue> : DefinitionFieldRule
{
    internal IEqualityComparer<TValue>? Comparer { get; init; }
    internal Func<TValue, CultureInfo, string?>? Format { get; init; }
    internal bool ApplyComparer { get; init; }
    internal bool ApplyFormat { get; init; }
    internal override Type ValueType => typeof(TValue);
    internal override bool HasFormat => ApplyFormat && Format is not null;
    internal override DefinitionFieldRule At(DefinitionPath path) => this with { Path = path };
    internal override bool HasSameComparer(DefinitionFieldRule? other)
        => other is DefinitionFieldRule<TValue> rule && ApplyComparer == rule.ApplyComparer &&
            ReferenceEquals(Comparer, rule.Comparer);
    internal override E.FieldCatalog<T> Configure<T>(E.FieldCatalog<T> catalog, E.FieldReference reference)
        => ApplyComparer && Comparer is { } comparer ? catalog.WithReplacedComparer(reference, comparer) : catalog;
    internal override E.FieldFormat? CreateFormat(E.FieldReference reference)
        => ApplyFormat && Format is { } format
            ? E.FieldFormat.Storage<TValue>(reference, (value, context) => format(value, context.Culture)) : null;
}

internal sealed partial class DefinitionContext
{
    internal E.StructureConfiguration? ReflectionRules { get; set; }

    [RequiresUnreferencedCode("Reflection schemas require public member and attribute metadata.")]
    internal E.StructureConfiguration? RulesForChild(DefinitionPath path, E.FieldKind kind)
    {
        if (!IsReflected) return null;
        var rules = ReflectionRules ?? E.StructureConfiguration.Empty;
        object? equality = null;
        if (kind == E.FieldKind.Scalar && rules.Rules.Count != 0 &&
            Find(path).Member is { DeclaringType: not null } member)
        {
            var parent = DeclaredType(new(path.Steps[..^1]));
            var owner = Nullable.GetUnderlyingType(parent) ?? parent;
            foreach (var pair in rules.Rules)
                if (pair.Key.Axis == E.OptionAxis.ElementEquality && pair.Key.DeclaredType == owner &&
                    pair.Key.Member is { } entry && entry.DeclaringType == member.DeclaringType &&
                    entry.Name == member.OriginalName)
                    equality = pair.Value.Value;
        }
        return rules.ForChild(kind, equality);
    }

    private readonly Dictionary<string, DefinitionFieldRule> fieldRules = new(StringComparer.Ordinal);
    // A batch has a finite set of declarations, even when the host is recursive.
    // Each placement retains the member object from the declaration.
    private sealed record AdditionRule(E.FieldReference Reference, StructureFieldContract? Contract);
    private Dictionary<E.PathSegment.Member, AdditionRule>? additions;

    internal void RegisterAddition(E.CatalogId owner, E.PathSegment.Member member, StructureFieldContract? contract)
    {
        additions ??= new(ReferenceEqualityComparer.Instance);
        additions.Add(member, new(new(owner, new(member.Id)), contract));
    }

    private AdditionRule? Addition(E.FieldDefinition field)
        => field.Member is { } member ? additions?.GetValueOrDefault(member) : null;

    internal void RequireLocalContract(E.FieldDefinition field, bool anonymousComparer = false)
    {
        if (Addition(field) is { } rule && (!anonymousComparer || rule.Contract?.ComparisonId is not null))
            throw new ArgumentException("Declare the shared contract when adding the scalar.", nameof(field));
    }

    internal bool HasPresentationRules
    {
        get
        {
            foreach (var rule in fieldRules.Values)
                if (rule.HasFormat) return true;
            return false;
        }
    }

    internal void CopyRulesFrom(DefinitionContext? source)
    {
        if (source is null) return;
        ReflectionRules = source.ReflectionRules;
        if (source.reflectedViews is not null) reflectedViews = new(source.reflectedViews);
        fixedIds = source.fixedIds;
        removedFieldIds = source.removedFieldIds;
        foreach (var pair in source.fieldRules) fieldRules.Add(pair.Key, pair.Value);
        if (source.additions is { } rules) additions = new(rules, ReferenceEqualityComparer.Instance);
    }

    // Each mounted view has a unique catalog ID. Keep its reflected properties scoped to
    // the view's declared type even when its mapper uses a different input type.
    private Dictionary<E.CatalogId, (DefinitionContext Source, int Start)>? reflectedViews;

    internal void ImportView<T>(DefinitionPath prefix, StructureSchema<T> view)
    {
        if (view.Context.IsReflected)
            (reflectedViews ??= []).Add(view.Catalog.Id, (view.Context, prefix.Steps.Length));
        ImportRules(prefix, view.Context);
    }

    private (DefinitionContext Source, int Start) DeclarationOwner(DefinitionPath path)
        => reflectedViews is not null && path.Steps.Length != 0 &&
            reflectedViews.TryGetValue(Find(path).Reference.CatalogId, out var placement) ? placement : (this, 0);

    internal void ImportRules(string id, DefinitionContext child, bool repeated)
    {
        var prefix = DefinitionPath.Members([id]);
        if (repeated) prefix = prefix.Element();
        ImportChild(prefix, child);
    }

    // 名前付きの子でも、一覧の匿名要素でも、同じ配置に規則と ID を移す。
    internal void ImportChild(DefinitionPath prefix, DefinitionContext child)
    {
        ImportRules(prefix, child);
        ImportFieldIds(prefix, child);
    }

    internal void ImportRules(DefinitionPath prefix, DefinitionContext child)
    {
        if (ReferenceEquals(child, this)) return;
        foreach (var rule in child.fieldRules.Values)
        {
            var path = prefix.Concat(rule.Path);
            fieldRules.Add(RuleKey(path), rule.At(path));
        }
    }

    internal void RegisterScalar<TValue>(string id, IEqualityComparer<TValue>? comparer,
        Func<TValue, CultureInfo, string?>? format, StructureFieldContract? contract)
    {
        if (comparer is null && format is null && contract is null) return;
        var path = DefinitionPath.Members([id]);
        fieldRules.Add(RuleKey(path), new DefinitionFieldRule<TValue>
        {
            Path = path,
            FromBuilder = true,
            Comparer = comparer,
            Format = format,
            Contract = contract
        });
    }

    internal void SetComparer<TValue>(DefinitionPath path, IEqualityComparer<TValue> comparer, string? comparisonId,
        StructureFieldContract? declared)
    {
        if (comparisonId is not null) ArgumentException.ThrowIfNullOrWhiteSpace(comparisonId);
        var previous = Rule<TValue>(path);
        var contract = previous.Contract ?? declared;
        if (contract is not null)
            contract = contract.WithComparison(comparisonId);
        else if (comparisonId is not null)
            contract = new(comparisonId: comparisonId);
        fieldRules[RuleKey(path)] = previous with { Comparer = comparer, ApplyComparer = true, Contract = contract };
    }

    internal void SetVariant<TValue>(DefinitionPath path, E.CatalogVariantDescriptor descriptor)
        => fieldRules[RuleKey(path)] = Rule<TValue>(path) with { Variant = descriptor };

    internal void SetFormat<TValue>(DefinitionPath path, Func<TValue, CultureInfo, string?> format)
        => fieldRules[RuleKey(path)] = Rule<TValue>(path) with { Format = format, ApplyFormat = true };

    internal void SetContract<TValue>(DefinitionPath path, StructureFieldContract contract)
        => fieldRules[RuleKey(path)] = Rule<TValue>(path) with { Contract = contract };

    private DefinitionFieldRule<TValue> Rule<TValue>(DefinitionPath path)
    {
        if (!fieldRules.TryGetValue(RuleKey(path), out var rule)) return new() { Path = path };
        return rule as DefinitionFieldRule<TValue>
            ?? throw new ArgumentException("The configured field type does not match the field handle.", nameof(path));
    }

    internal E.FieldCatalog<T> ConfigureCatalog<T>(E.FieldCatalog<T> catalog, DefinitionContext? previous = null)
    {
        Attach(catalog);
        foreach (var (key, rule) in fieldRules)
        {
            var field = Find(rule.Path);
            if (field.Kind != E.FieldKind.Scalar || field.ValueType != rule.ValueType)
                throw new ArgumentException("The configured field type does not match the schema.");
            if (rule.Variant is { } variant && !ReferenceEquals(field.Variant, variant))
                catalog = catalog.WithVariant(field.Reference, variant);
            if (!rule.HasSameComparer(previous?.fieldRules.GetValueOrDefault(key)))
                catalog = rule.Configure(catalog, field.Reference);
        }
        return catalog;
    }

    internal E.PresentationConfiguration CreatePresentation<T>(E.FieldCatalog<T> catalog,
        E.PresentationConfiguration? defaults = null)
    {
        defaults ??= E.PresentationConfiguration.Empty;
        if (!HasPresentationRules) return defaults;
        var formats = fieldRules.Values.Where(rule => rule.HasFormat)
            .Select(rule => rule.CreateFormat(Find(rule.Path).Reference))
            .OfType<E.FieldFormat>().ToArray();
        return formats.Length == 0 ? defaults : catalog.CreatePresentation(defaults, formats);
    }

    internal StructureFieldContract? ContractAt(DefinitionPath path, E.FieldDefinition field)
        => Addition(field)?.Contract ?? fieldRules.GetValueOrDefault(RuleKey(path))?.Contract
            ?? field.DeclaredContract;

    internal StructureFieldContract? ContractFor(E.FieldDefinition field)
    {
        if (Addition(field) is { } addition) return addition.Contract;
        foreach (var rule in fieldRules.Values)
            if (rule.Contract is not null && Find(rule.Path).Reference == field.Reference) return rule.Contract;
        return field.DeclaredContract;
    }

    internal IEnumerable<(E.FieldReference Reference, StructureFieldContract Contract)> Contracts()
    {
        foreach (var rule in fieldRules.Values)
        {
            if (rule.Contract is not { } contract) continue;
            var field = Find(rule.Path);
            // An override identical to an inherited contract should not create
            // a new occurrence in the snapshot just because a deep path was used.
            if (!rule.FromBuilder && contract == field.DeclaredContract) continue;
            yield return (field.Reference, contract);
        }
        if (additions is not null)
            foreach (var rule in additions.Values)
                if (rule.Contract is { } contract) yield return (rule.Reference, contract);
    }

    // Length-prefixing keeps member IDs containing '/', brackets or separators distinct.
    private static string RuleKey(DefinitionPath path)
        => string.Concat(path.Steps.Select(step => step is null ? "e;" : "m" + step.Length.ToString(CultureInfo.InvariantCulture) + ":" + step));
}
