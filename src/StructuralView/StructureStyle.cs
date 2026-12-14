using System.Globalization;
using System.Numerics;
using E = StructuralView.Engine;

namespace StructuralView;

/// <summary>表示する項目の配置です。</summary>
public enum StructureLayout
{
    /// <summary>単一結果はツリー、比較結果は表です。</summary>
    Auto,
    /// <summary>全項目を一つの表に表示します。</summary>
    Flat,
    /// <summary>階層を保って表示します。</summary>
    Tree,
    /// <summary>グループごとに表を分けます。</summary>
    Grouped
}

/// <summary>表示の言語・書式・配置です。元の値と差分は変えません。</summary>
public sealed class StructureStyle
{
    /// <summary>値の表示カルチャです。</summary>
    public CultureInfo Culture { get; init; } = CultureInfo.CurrentCulture;
    /// <summary>項目名と見出しの表示言語です。</summary>
    public CultureInfo UICulture { get; init; } = CultureInfo.CurrentUICulture;
    /// <summary>数値、数値を含む帳票値、数値キーの表示書式です。項目固有の書式を優先し、nullでは元の定義を使います。</summary>
    public string? NumberFormat { get; init; }
    /// <summary>項目の配置です。</summary>
    public StructureLayout Layout { get; init; }
    /// <summary>比較結果に差分に関連する行だけを表示します。</summary>
    public bool DifferencesOnly { get; init; } = true;
    /// <summary>比較後に表示から隠す位置です。元のChangesには影響しません。</summary>
    public IReadOnlyList<StructurePath> HiddenPaths { get; init; } = Array.Empty<StructurePath>();

    internal E.PresentationContext Context()
    {
        ArgumentNullException.ThrowIfNull(Culture);
        ArgumentNullException.ThrowIfNull(UICulture);
        return new(Culture, UICulture);
    }
    internal E.ProjectionConfiguration? Projection()
    {
        ArgumentNullException.ThrowIfNull(HiddenPaths);
        if (HiddenPaths.Count == 0) return null;
        var builder = E.ProjectionConfiguration.CreateBuilder();
        foreach (var path in HiddenPaths)
        {
            ArgumentNullException.ThrowIfNull(path);
            builder.At(path.Inner).Ignore();
        }
        return builder.Build();
    }
    internal E.RenderConfiguration Configuration(E.PresentationConfiguration? defaults = null)
    {
        E.PresentationConfiguration? presentation = defaults;
        if (NumberFormat is { } format)
        {
            var builder = E.PresentationConfiguration.CreateBuilder();
            Add<byte>(); Add<sbyte>(); Add<short>(); Add<ushort>(); Add<int>(); Add<uint>();
            Add<long>(); Add<ulong>(); Add<nint>(); Add<nuint>(); Add<Int128>(); Add<UInt128>();
            Add<Half>(); Add<float>(); Add<double>(); Add<decimal>(); Add<BigInteger>(); Add<Complex>();
            var numericRules = builder.Build().Rules;
            var defaultRules = defaults?.Rules ?? E.PresentationRules.Empty;
            presentation = new(defaultRules with
            {
                Types = defaultRules.Types.SetItems(numericRules.Types),
                FieldFormatter = (origin, context) =>
                {
                    if (defaultRules.FieldFormatter?.Invoke(origin, context) is { } custom) return custom;
                    if (origin.Node is not E.StructureNode.Scalar scalar) return null;
                    if (scalar.Formatter?.Invoke(scalar.Value, context.Culture) is { } declared) return declared;
                    var type = scalar.DeclaredType;
                    return E.CatalogVariantDescriptor.Standard(type) is { } variant &&
                        E.CatalogNumericType.IsNumeric(variant.BasicType) && scalar.Value is IFormattable report
                        ? report.ToString(format, context.Culture) : null;
                }
            });
            void Add<TNumber>() where TNumber : struct, IFormattable
            {
                builder.For<TNumber>().Formatter((value, culture) => value.ToString(format, culture));
                builder.For<TNumber?>().Formatter((value, culture) => value?.ToString(format, culture));
            }
        }
        return new()
        {
            Layout = Layout switch
            {
                StructureLayout.Auto => null,
                StructureLayout.Flat => new E.RenderLayout.Flat(),
                StructureLayout.Tree => new E.RenderLayout.Tree(),
                StructureLayout.Grouped => new E.RenderLayout.Grouped(),
                _ => throw new ArgumentOutOfRangeException(nameof(Layout))
            },
            Presentation = presentation
        };
    }
}
