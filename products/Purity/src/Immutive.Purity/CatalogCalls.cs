using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // This handles only the call itself. The normal traversal still inspects
    // receivers and arguments, including arguments of an unverified call.
    private bool CatalogCall(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        var rule = FrameworkCatalog.Lookup(compilation, method);
        if (rule == FrameworkRule.Unknown) return false;
        if (InterceptedQuery(call))
        {
            Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "intercepted framework call");
            return true;
        }

        var p = method.Parameters;
        switch (rule)
        {
            case FrameworkRule.Pure:
                return true;
            case FrameworkRule.MayThrow:
                return MayFail(call, $"{MemberName(method)} may receive an invalid argument or exceed its range");
            case FrameworkRule.Math:
                return CoreLibrary.MathRisk(call, Stable) is not { } risk || MayFail(call, risk);
            case FrameworkRule.Text:
            case FrameworkRule.Comparison:
                if (p.Length != 0 && p[p.Length - 1].Type.Name == "StringComparison")
                {
                    var mode = Argument(call, p.Length - 1);
                    if (mode?.ConstantValue.Value is (int)System.StringComparison.CurrentCulture or
                        (int)System.StringComparison.CurrentCultureIgnoreCase) goto case FrameworkRule.Culture;
                    if (mode == null || !Guards.IsFixedComparison(mode))
                    {
                        Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(),
                            $"string.{method.Name} requires a fixed comparison such as StringComparison.Ordinal");
                        return true;
                    }
                }
                if (rule == FrameworkRule.Comparison)
                    return method.Name is "Equals" || method.Name == "Compare" && p.Length == 3 ||
                        MayFail(call, "string argument or range may be invalid");
                return TextCall(call);
            case FrameworkRule.IntegerText:
                // The default decimal representation of a negative integer uses
                // NumberFormatInfo.NegativeSign. Do not guess the sign of a variable.
                if (call.Instance?.ConstantValue.Value is not (sbyte or short or int or long)) return false;
                if (call.Instance.ConstantValue.Value is sbyte and < 0 or short and < 0 or int and < 0 or long and < 0)
                    goto case FrameworkRule.Culture;
                return true;
            case FrameworkRule.Numeric:
                if (Argument(call, p.Length - 1)?.ConstantValue is { HasValue: true, Value: null })
                    goto case FrameworkRule.Culture;
                if (!InvariantProvider(call, p.Length - 1)) return false;
                if (method.Name == "Parse") return MayFail(call, "numeric text may be invalid or outside its range");
                return p.Length == 1 || Argument(call, 0)?.ConstantValue.Value is string format &&
                    NumericFormat(format, method.ContainingType.SpecialType) ||
                    MayFail(call, "numeric format may be invalid");
            case FrameworkRule.Provider:
                var provider = Argument(call, p.Length - 1);
                if (provider?.ConstantValue is { HasValue: true, Value: null })
                {
                    // String falls back to CurrentCulture. Char throws instead.
                    if (method.ContainingType.SpecialType == SpecialType.System_String)
                        goto case FrameworkRule.Culture;
                    return MayFail(call, "culture may be null");
                }
                if (provider is not IPropertyReferenceOperation read || !IsInvariant(read)) return false;
                return method.ContainingType.SpecialType == SpecialType.System_Char || TextCall(call);
            case FrameworkRule.Clock:
                if (!SystemClock(call.Instance)) return false;
                goto case FrameworkRule.Effect;
            case FrameworkRule.Random:
                if (call.Instance is IParameterReferenceOperation input && Stable(input) ||
                    call.Instance is IFieldReferenceOperation { Field.IsStatic: true } ||
                    call.Instance is IPropertyReferenceOperation shared &&
                        FrameworkCatalog.Lookup(compilation, shared.Property) == FrameworkRule.Effect)
                    goto case FrameworkRule.Effect;
                return false;
            case FrameworkRule.Interlocked:
                if (Argument(call, 0) is not IFieldReferenceOperation { Field.IsStatic: true }) return false;
                goto case FrameworkRule.Effect;
            case FrameworkRule.Culture:
                Report(PurityAnalyzer.Effect, call.Syntax.GetLocation(),
                    $"uses the current culture in {MemberName(method)}");
                return true;
            case FrameworkRule.Effect:
                Report(PurityAnalyzer.Effect, call.Syntax.GetLocation(),
                    $"{FrameworkEffects.Describe(method, rule).Action} {MemberName(method)}");
                return true;
            default:
                return false;
        }
    }

    private bool TextCall(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        if (call.Instance == null || !CoreLibrary.NonNullString(call.Instance))
            return MayFail(call, "string receiver may be null");
        if (method.Name is "PadLeft" or "PadRight")
            return Argument(call, 0)?.ConstantValue.Value is int width && width >= 0 ||
                MayFail(call, "padding width may be negative");
        if (method.Parameters.IsEmpty || method.Parameters[0].Type.SpecialType != SpecialType.System_String ||
            method.Name == "Equals") return true;
        var value = Argument(call, 0);
        if (method.Name == "Replace")
            return value?.ConstantValue.Value is string { Length: > 0 } ||
                MayFail(call, "old value may be empty or null");
        return value != null && CoreLibrary.NonNullString(value) || MayFail(call, "search text may be null");
    }
}
