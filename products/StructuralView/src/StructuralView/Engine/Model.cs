using System.Globalization;

namespace Immutive.StructuralView.Engine;

internal static class DisplayFormatting
{
    internal static string Format(object? value, CultureInfo culture)
        => value switch
        {
            null => "(null)",
            double x => x.ToString("R", culture),
            float x => x.ToString("R", culture),
            Half x => x.ToString("R", culture),
            decimal x => x.ToString("G", culture),
            DateTime x => x.ToString("O", culture),
            DateTimeOffset x => x.ToString("O", culture),
            DateOnly x => x.ToString("O", culture),
            TimeOnly x => x.ToString("O", culture),
            TimeSpan x => x.ToString("c", culture),
            Guid x => x.ToString("D"),
            IFormattable x => x.ToString(null, culture) ?? "",
            _ => value.ToString() ?? ""
        };
}
/// <summary>Scalar変更の左右の表示文字列。</summary>
internal sealed record ScalarChangeDisplay
{
    internal ScalarChangeDisplay(string before,string after)
    { Before=before; After=after; }
    /// <summary>変更前の表示文字列。</summary>
    public string Before { get; }
    /// <summary>変更後の表示文字列。</summary>
    public string After { get; }

    /// <summary>変更前後の表示文字列が序数比較で一致するか判定します。</summary>
    public bool HasDisplayCollision=>StringComparer.Ordinal.Equals(Before,After);
}
