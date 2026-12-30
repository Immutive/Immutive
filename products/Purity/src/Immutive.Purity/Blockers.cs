using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // A separate, opt-in pass over the entry declaration. Never let facts,
    // budgets or assumptions from this pass affect the actual inspection.
    // These are outstanding obligations, not counts of impure expressions.
    private ImmutableDictionary<string, string?> Blockers(IMethodSymbol method)
    {
        path.Add(method);
        SetFactoryScope(method);
        var codes = new List<string>();
        if (!SafeTypeInitialization(method.ContainingType) && Utf8Initializer(method.ContainingType) == null)
            codes.Add("initializer");
        if ((method.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0) codes.Add("lock");
        if (method.IsGenericMethod && !GenericHelper(method)) codes.Add("generic");
        if (method.IsVirtual || method.IsAbstract) codes.Add("dispatch");
        if (method.IsAsync) codes.Add("async");
        if (method.IsExtern) codes.Add("extern");
        if (method.RefKind != RefKind.None) codes.Add("ref-result");
        IOperation? body = null;
        if (NullFallback(method) != null) return BlockerProperties(codes);
        foreach (var parameter in method.Parameters)
        {
            token.ThrowIfCancellationRequested();
            if (parameter.Ordinal >= 32)
            {
                codes.Add("truncated");
                break;
            }
            if (!SatisfiesParameter(method, parameter, ref body))
                codes.Add((parameter.RefKind == RefKind.None ? "parameter:" : "ref:") +
                    parameter.Ordinal.ToString(CultureInfo.InvariantCulture));
        }
        if (!SatisfiesReceiver(method, ref body)) codes.Add("receiver");
        if (!method.ReturnsVoid && !ParameterValue(method.ReturnType, method)) codes.Add("result");
        if (remaining < 0 || inputBudget < 0 || useBudget < 0) codes.Add("limit");
        return BlockerProperties(codes);
    }

    private static ImmutableDictionary<string, string?> BlockerProperties(List<string> codes) =>
        ImmutableDictionary<string, string?>.Empty.Add("Immutive.Purity.Blockers", string.Join(";", codes));
}
