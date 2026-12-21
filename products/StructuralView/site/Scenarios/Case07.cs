// Input: Parcel number | 荷物番号
// Try: Change the case of two codes. Only the seal code needs an exact match. | 二つのコードを大文字にします。封印コードだけは大文字と小文字を区別します。
using Immutive.StructuralView;

namespace Scenarios.Case07;

internal sealed record Parcel(string Route, string Seal);

public static class Example
{
    public static string Run(int input)
    {
        // Share a default comparer. TypeRules.cs also covers type defaults via Reflection.
        // 共通の比較器を指定する。TypeRules.cs は Reflection の型別の既定値も扱う。
        var folded = StringComparer.OrdinalIgnoreCase;
        var standard = StructureSchema.Define<Parcel>("parcel", b =>
        {
            b.Scalar(nameof(Parcel.Route), p => p.Route, comparer: folded);
            b.Scalar(nameof(Parcel.Seal), p => p.Seal, comparer: folded);
        });
        var seal = standard.GetField<string>(nameof(Parcel.Seal));
        var audit = standard.WithComparer(seal, StringComparer.Ordinal, "exact");
        var before = new Parcel($"r{input}", $"s{input}");
        var after = new Parcel($"R{input}", $"S{input}");
        var change = audit.Compare(before, after).Changes.Single();
        var ordinary = standard.Compare(before, after);
        if (change.Path[0].MemberId != nameof(Parcel.Seal) || ordinary.HasChanges)
            throw new InvalidOperationException("The seal rule escaped its scope.");
        return $"Standard = {ordinary.Changes.Count()}   Audit = {change.Path}  {change.Before!.Value} → {change.After!.Value}";
    }
}
