using System.Globalization;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

public sealed partial class StructureSchema<T>
{
    /// <summary>独自の状態型から通常値を取り出す規則を登録し、基本型を明示します。</summary>
    /// <remarks>取得値は元の型のままです。比較と書式は変更しません。格納値が null なら抽出しません。
    /// 通常値自体が null の場合は (true, null) で区別できます。</remarks>
    public StructureSchema<T> WithVariant<TStorage, TBasic>(StructureField<T, TStorage> field,
        Func<TStorage, (bool IsValue, TBasic Value)> extract)
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(extract);
        if (field.Validate(context).Variant is not null)
            throw new ArgumentException("A variant is already declared for this field.", nameof(field));
        var changed = new DefinitionContext(context.Family, source: context);
        changed.SetVariant<TStorage>(field.Path, E.CatalogVariantDescriptor.Runtime(extract));
        return WithCatalog(Catalog, changed);
    }

    /// <summary>通常値どうしとそれ以外の状態どうしの比較器を分けます。異なる区分は常に区別します。</summary>
    /// <remarks>この項目の比較器だけを差し替えます。要素の照合と表示書式は変更しません。</remarks>
    public StructureSchema<T> WithVariantComparer<TStorage, TBasic>(StructureField<T, TStorage> field,
        IEqualityComparer<TBasic> basic, IEqualityComparer<TStorage> other, string? comparisonId = null)
    {
        ArgumentNullException.ThrowIfNull(basic);
        ArgumentNullException.ThrowIfNull(other);
        var extract = Extractor<TStorage, TBasic>(field);
        return WithComparer(field, new E.CatalogVariantComparer<TStorage, TBasic>(extract, basic, other), comparisonId);
    }

    /// <summary>通常値の書式と、それ以外の状態や格納値の null に対する書式を分けます。</summary>
    /// <remarks>通常値の書式が null を返すときは基本値の既定書式を使います。値と比較結果は変えません。</remarks>
    public StructureSchema<T> WithVariantFormat<TStorage, TBasic>(StructureField<T, TStorage> field,
        Func<TBasic, CultureInfo, string?> basic, Func<TStorage, CultureInfo, string?> other)
    {
        ArgumentNullException.ThrowIfNull(basic);
        ArgumentNullException.ThrowIfNull(other);
        var extract = Extractor<TStorage, TBasic>(field);
        return WithFormat(field, (storage, culture) =>
        {
            if (storage is null) return other(storage, culture);
            var result = extract(storage);
            return result.IsValue
                ? basic(result.Value, culture) ?? E.DisplayFormatting.Format(result.Value, culture)
                : other(storage, culture);
        });
    }

    private Func<TStorage, (bool IsValue, TBasic Value)> Extractor<TStorage, TBasic>(StructureField<T, TStorage> field)
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(field);
        var descriptor = field.Validate(context).Variant
            ?? throw new ArgumentException("Declare a variant for this field first.", nameof(field));
        return descriptor.Extractor<TStorage, TBasic>();
    }
}
