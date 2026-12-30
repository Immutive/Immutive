using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Immutive.Invariants.Generator;

// A competing, independent experiment. Keep the first proven, division-heavy
// rule only. The cutoffs below are experimental, not claims about JIT cost.
internal sealed partial class Trial
{
    private int chosen = -1;
    private bool Selective => symbols.Contains("TRIAL_ADAPTIVE");

    internal void Candidate(IMethodSymbol method)
    {
        if (!Selective || chosen >= 0 || !NextSafe) return;
        var syntax = method.DeclaringSyntaxReferences.Single().GetSyntax();
        int count = syntax.DescendantNodes().OfType<BinaryExpressionSyntax>()
            .Count(e => e.IsKind(SyntaxKind.DivideExpression) || e.IsKind(SyntaxKind.ModuloExpression));
        if (count >= 8) chosen = rules.Count;
    }

    private void Select(StringBuilder s, string cache, string errors)
    {
        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (i != chosen)
            {
                s.AppendLine($"        if ({rule.Expression}) {errors}.Add({cache}.Rule{i}.Failure);");
                continue;
            }
            var comparisons = string.Join(" && ", rule.Fields.Select((field, index) => $"__trialCell.V{index} == @{field}"));
            var assignments = string.Join(" ", rule.Fields.Select((field, index) => $"__trialCell.V{index} = @{field};"));
            s.AppendLine($$"""
                        ref var __trialCell = ref {{cache}}.Last;
                        bool __trialRejected;
                        if (__trialCell.Wait > 0)
                        {
                            --__trialCell.Wait;
                            __trialRejected = {{rule.Expression}};
                        }
                        else if (__trialCell.Valid && {{comparisons}})
                        {
                            __trialRejected = __trialCell.Rejected;
                            __trialCell.Misses = 0;
                        }
                        else
                        {
                            __trialRejected = {{rule.Expression}};
                            {{assignments}}
                            __trialCell.Rejected = __trialRejected;
                            __trialCell.Valid = true;
                            if (++__trialCell.Misses >= 4)
                            {
                                __trialCell.Wait = 16;
                                __trialCell.Misses = 0;
                                __trialCell.Valid = false;
                            }
                        }
                        if (__trialRejected) {{errors}}.Add({{cache}}.Rule{{i}}.Failure);
                """);
        }
    }
}
