using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Immutive.StructuralView.Generator;

public sealed partial class StructureSchemaGenerator
{
    private enum IndexMode { Off, Auto, Explain }

    // The editor belongs to the file that declares the schema, even when a row is declared elsewhere.
    private static IndexMode EditingMode(GeneratorAttributeSyntaxContext target, AnalyzerConfigOptionsProvider options)
    {
        if (!options.GlobalOptions.TryGetValue("build_property.ImmutiveOptimizeEditingV1", out var mode) ||
            mode is not ("auto" or "explain") ||
            options.GetOptions(target.TargetNode.SyntaxTree).TryGetValue("immutive_optimize", out var choice) &&
            string.Equals(choice, "off", StringComparison.OrdinalIgnoreCase)) return IndexMode.Off;
        return mode == "explain" ? IndexMode.Explain : IndexMode.Auto;
    }

    private sealed class RowIndexPlan
    {
        private readonly bool explain;
        private readonly string? unavailable;
        private readonly INamedTypeSymbol? marker;
        private readonly INamedTypeSymbol? array;

        internal RowIndexPlan(GeneratorAttributeSyntaxContext target, IndexMode mode, Node root, List<Node> nodes)
        {
            explain = mode == IndexMode.Explain;
            var compilation = target.SemanticModel.Compilation;
            marker = compilation.Assembly.GetTypeByMetadataName("Immutive.Immutability.ImmutableAttribute");
            array = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableArray`1");
            // The generator also loads in Roslyn versions that predate C# 14.
            if (!LanguageVersionFacts.TryParse("14.0", out var minimum) ||
                ((CSharpParseOptions)target.TargetNode.SyntaxTree.Options).LanguageVersion < minimum)
                unavailable = "requires C# 14 or later";
            else if (!HasMarker(target.TargetSymbol))
                unavailable = "model requires [Immutable]";
            else if (!SupportsIndex(compilation))
                unavailable = "Editing does not provide IndexedRows";
            // A recursive model also binds Fields0 below the root.
            else if (nodes.Any(node => node.Members.Any(member => member.Child == root)))
                unavailable = "model also appears below the root";
        }

        // Core carries the generator. A separately referenced Editing may only have Rows.
        private static bool SupportsIndex(Compilation compilation)
        {
            var scope = compilation.GetTypeByMetadataName("Immutive.StructuralView.Editing.EditScope`1");
            return scope?.ContainingAssembly.Name == "Immutive.StructuralView.Editing" &&
                scope.GetMembers("IndexedRows").OfType<IMethodSymbol>().Any(m =>
                    m is { DeclaredAccessibility: Accessibility.Public, IsStatic: false, Arity: 2, Parameters.Length: 7 });
        }

        private bool HasMarker(ISymbol type) => marker != null &&
            type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker));

        internal bool Select(StringBuilder output, bool root, Member table, INamedTypeSymbol row,
            ISymbol key, int slot, CancellationToken token)
        {
            string? reason = unavailable;
            if (reason == null)
            {
                if (!root) reason = "requires a table directly on the model";
                else if (array?.ContainingAssembly.Name != "System.Collections.Immutable" ||
                    !SymbolEqualityComparer.Default.Equals(table.Type.OriginalDefinition, array))
                    reason = "requires ImmutableArray";
                else if (!HasMarker(row)) reason = "row requires [Immutable]";
                else if (slot < 0) reason = "missing key member slot";
                else if (!PositionalKey(row, key, token)) reason = "requires a positional int key on a sealed record class";
            }
            Explain(output, table, reason);
            return reason == null;
        }

        internal void Explain(StringBuilder output, Member table, string? reason)
        {
            if (!explain) return;
            output.Append("// Optimize ").Append(table.Symbol.Name).Append(": ");
            if (reason == null) output.AppendLine("selected IndexedRows for an immutable array and positional int key");
            else output.Append("skipped - ").AppendLine(reason);
        }

        // [Immutable] expresses intent. The key read itself must be a compiler-synthesized getter.
        private static bool PositionalKey(INamedTypeSymbol row, ISymbol key, CancellationToken token) =>
            row is { TypeKind: TypeKind.Class, IsSealed: true, IsRecord: true,
                BaseType.SpecialType: SpecialType.System_Object, DeclaringSyntaxReferences.Length: 1 } &&
            row.DeclaringSyntaxReferences[0].GetSyntax(token) is RecordDeclarationSyntax { ParameterList: not null } declaration &&
            !declaration.Modifiers.Any(SyntaxKind.PartialKeyword) &&
            key is IPropertySymbol { Type.SpecialType: SpecialType.System_Int32, RefKind: RefKind.None,
                IsStatic: false, IsVirtual: false, IsAbstract: false, IsOverride: false, IsPartialDefinition: false,
                PartialDefinitionPart: null, GetMethod.IsExtern: false, DeclaringSyntaxReferences.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(key.ContainingType, row) &&
            key.DeclaringSyntaxReferences[0].GetSyntax(token) is ParameterSyntax;
    }
}
