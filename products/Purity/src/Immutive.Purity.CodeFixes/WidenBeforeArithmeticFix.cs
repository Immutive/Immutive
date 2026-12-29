using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Immutable;
using System.Composition;
using System.Threading.Tasks;

namespace Immutive.Purity;

// Leave validation policy to the caller. Widening changes the outcome for
// overflow inputs, so offer a preview at one explicit long conversion only.
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(WidenBeforeArithmeticFix)), Shared]
public sealed class WidenBeforeArithmeticFix : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ["PURE002"];
    public override FixAllProvider? GetFixAllProvider() => null;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var token = context.CancellationToken;
        var root = await context.Document.GetSyntaxRootAsync(token).ConfigureAwait(false);
        if (root?.FindNode(context.Span, getInnermostNodeForTie: true) is not BinaryExpressionSyntax binary ||
            binary.Span != context.Span || binary.ContainsDirectives || binary.ContainsDiagnostics) return;
        SyntaxNode? parent = binary.Parent;
        while (parent is ParenthesizedExpressionSyntax) parent = parent.Parent;
        if (parent is not CastExpressionSyntax cast) return;
        var model = await context.Document.GetSemanticModelAsync(token).ConfigureAwait(false);
        if (model?.GetOperation(cast, token) is not IConversionOperation
            {
                Type.SpecialType: SpecialType.System_Int64, OperatorMethod: null, Conversion.IsNumeric: true,
                Operand: IBinaryOperation { IsChecked: true, IsLifted: false, OperatorMethod: null,
                    OperatorKind: BinaryOperatorKind.Multiply or BinaryOperatorKind.Add or BinaryOperatorKind.Subtract,
                    Type.SpecialType: SpecialType.System_Int32, LeftOperand.Type.SpecialType: SpecialType.System_Int32,
                    RightOperand.Type.SpecialType: SpecialType.System_Int32 }
            } || model.GetTypeInfo(binary.Left, token).Type?.SpecialType != SpecialType.System_Int32) return;

        var wide = SyntaxFactory.CastExpression(SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.LongKeyword)),
            SyntaxFactory.ParenthesizedExpression(binary.Left.WithoutTrivia())).WithTriviaFrom(binary.Left);
        context.RegisterCodeFix(CodeAction.Create(
            "Compute in long to avoid checked int overflow",
            ct => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(binary.Left, wide))),
            "ComputeInInt64"), context.Diagnostics);
    }
}
