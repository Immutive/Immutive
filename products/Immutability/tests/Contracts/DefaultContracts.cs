using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class DefaultContracts
{
    public static async Task Check(CSharpCompilation empty, Immutive.Immutability.ImmutabilityAnalyzer analyzer)
    {
        MetadataReference? dependency = null;
        const string enabled = "[assembly: Immutive.Immutability.ModelContracts.ByDefault]";
        const string models = """
            using Immutive.Immutability;
            sealed record Frozen(int Count);
            sealed record Line(int[] Data);
            sealed record Safe(Frozen Value);
            sealed record Order(Line Item);
            readonly record struct Code(int Id);
            struct Draft { public int Count; }
            class Open { }
            sealed record View(IShape Shape);
            sealed record External(System.Version Revision);
            [AssumeImmutable] sealed record Trusted(int[] Items);
            sealed record Stale(Trusted Value);
            interface IShape { }
            enum Choice { One, Two }
            delegate int Read();
            static class Rules { public static int State; }
            [Immutive.Immutability.ModelContracts.Mutable] sealed record Editor(int[] Items);
            sealed record History(Editor Snapshot);
            [Immutive.Immutability.ModelContracts.Mutable] class Outer { public sealed record Inner(int[] Data); }
            [Immutable] sealed record Explicit(int[] Data);
            [Other.Mutable] sealed record OtherMarker(int[] Data);
            namespace Other { internal sealed class MutableAttribute : System.Attribute { } }
            """;
        await Verify("default off", "", models, ("Explicit", "IMM001", "Explicit.Data (array int[])"));
        await Verify("default on", enabled, models,
            ("Line", "IMM001", "Line.Data (array int[])"),
            ("Order", "IMM001", "Order.Item.Data (array int[])"),
            ("Draft", "IMM001", "Draft.Count (writable field)"),
            ("Open", "IMM002", "Open (unsealed class)"),
            ("View", "IMM002", "View.Shape (unverified type IShape)"),
            ("External", "IMM002", "External.Revision (unverified type Version)"),
            ("Trusted", "IMM001", "Trusted.Items (array int[])"),
            ("Stale", "IMM001", "Stale.Value.Items (array int[])"),
            ("History", "IMM001", "History.Snapshot (declared mutable Editor)"),
            ("Inner", "IMM001", "Inner.Data (array int[])"),
            ("Explicit", "IMM001", "Explicit.Data (array int[])"),
            ("OtherMarker", "IMM001", "OtherMarker.Data (array int[])"),
            ("MutableAttribute", "IMM002", "MutableAttribute (non-object base class)"));
        await Verify("default removed", "", models, ("Explicit", "IMM001", "Explicit.Data (array int[])"));
        await Verify("unrelated marker", "[assembly: Other.ImmutableByDefault]", """
            sealed record Unchecked(int[] Data);
            namespace Other { internal sealed class ImmutableByDefaultAttribute : System.Attribute { } }
            """);
        await Verify("conflicting contracts", "", """
            using Immutive.Immutability;
            [Immutable, Immutive.Immutability.ModelContracts.Mutable] sealed class Conflict { }
            [AssumeImmutable, Immutive.Immutability.ModelContracts.Mutable] sealed class Editor { }
            [Immutable] sealed record Holder(Editor Current);
            """, ("Conflict", "IMM001", "Conflict (conflicting Immutable and Mutable declarations)"),
                 ("Holder", "IMM001", "Holder.Current (declared mutable Editor)"));
        await Verify("partial type and generated code", enabled, """
            sealed partial class Handwritten { }
            sealed partial class Excluded { public int X; }
            """, ("Handwritten", "IMM001", "Handwritten.Data (array int[])"));
        await Verify("generic inputs", enabled, """
            using Immutive.Immutability;
            [Immutive.Immutability.ModelContracts.Mutable] sealed record Builder<T>(T Value);
            sealed record Holder(Builder<int> Draft);
            sealed record Leaf(int[] Data);
            sealed record Tree(System.Collections.Immutable.ImmutableArray<Leaf> Leaves);
            """, ("Holder", "IMM001", "Holder.Draft (declared mutable Builder<int>)"),
                 ("Leaf", "IMM001", "Leaf.Data (array int[])"),
                 ("Tree", "IMM001", "Tree.Leaves<T>.Data (array int[])"));
        var vendorSource = CSharpSyntaxTree.ParseText("""
            using Immutive.Immutability;
            namespace Vendor;
            [Immutive.Immutability.ModelContracts.Mutable] public sealed record Editor(int[] Items);
            [Immutable] public sealed record Saved(int Value);
            """);
        CSharpGeneratorDriver.Create(new Immutive.Immutability.MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            empty.WithAssemblyName("Vendor").AddSyntaxTrees(vendorSource), out var vendor, out _);
        dependency = Emit(vendor);

        await Verify("external declarations", """
            [assembly: Immutive.Immutability.AssumeImmutable(typeof(Vendor.Editor))]
            """, """
            using Immutive.Immutability;
            [Immutable] sealed record History(Vendor.Editor Snapshot);
            [Immutable] sealed record Imported(Vendor.Saved Snapshot);
            """, ("History", "IMM001", "History.Snapshot (declared mutable Editor)"),
                 ("Imported", "IMM002", "Imported.Snapshot (unverified type Vendor.Saved)"));
        const string optional = """
            [assembly: Immutive.Immutability.AssumeImmutable(typeof(Vendor.Editor))]
            """;
        const string stored = "[Immutive.Immutability.Immutable] sealed record History(Vendor.Editor Snapshot);";
        foreach (var preview in new[] { true, false })
        {
            // A hand-written pair with the old names in a 1.0.x project does
            // not have the generator's two AttributeUsage contracts.
            var reference = CSharpSyntaxTree.ParseText($$"""
                using System;
                namespace Immutive.Immutability
                {
                    internal sealed class ImmutableAttribute : Attribute {}
                    {{(preview ? "[AttributeUsage(AttributeTargets.Assembly, Inherited = false)]" : "")}}
                    internal sealed class ImmutableByDefaultAttribute : Attribute {}
                    {{(preview ? "[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]" : "")}}
                    internal sealed class MutableAttribute : Attribute {}
                }
                namespace Vendor
                {
                    [Immutive.Immutability.Mutable] public sealed record Editor(int[] Items);
                }
                """);
            dependency = Emit(empty.WithAssemblyName("Vendor").AddSyntaxTrees(reference));
            await Verify($"external preview {preview}", optional, stored, preview
                ? [("History", "IMM001", "History.Snapshot (declared mutable Editor)")] : []);
        }
        dependency = null;
        await Verify("explicit marker in generated part", enabled, """
            sealed partial class Model { public int Count; }
            [Immutive.Immutability.Immutable] sealed partial class Preferred { public int Count; }
            """, ("Model", "IMM001", "Model.Count (writable field)"),
                 ("Preferred", "IMM001", "Preferred.Count (writable field)"));
        // Adding the package must not change existing user-defined attributes.
        await Verify("unqualified legacy names", "", """
            using Immutive.Immutability;
            using OldApp;
            [assembly: ImmutableByDefault]
            [Mutable] sealed record Draft(int[] Items);
            sealed record Unchecked(int[] Items);
            [Immutable] sealed record Saved(int[] Items);
            namespace OldApp
            {
                sealed class MutableAttribute : System.Attribute {}
                sealed class ImmutableByDefaultAttribute : System.Attribute {}
            }
            """, ("Saved", "IMM001", "Saved.Items (array int[])"));
        await Verify("alias with global names", "", """
            using Model = Immutive.Immutability.ModelContracts;
            [assembly: Model.ByDefault]
            [Model.Mutable] sealed record Draft(int Count);
            sealed record Order(Draft Current);
            sealed record Saved(int Count);
            static class Container {}
            sealed class MutableAttribute : System.Attribute {}
            sealed class ImmutableByDefaultAttribute : System.Attribute {}
            """, ("Order", "IMM001", "Order.Current (declared mutable Draft)"),
                 ("MutableAttribute", "IMM002", "MutableAttribute (non-object base class)"),
                 ("ImmutableByDefaultAttribute", "IMM002", "ImmutableByDefaultAttribute (non-object base class)"));
        await Verify("static import preserves application marker", "", """
            using OldApp;
            namespace Orders
            {
                using static Immutive.Immutability.ImmutableAttribute;
                [Mutable] sealed record Draft(int Count);
                [Immutive.Immutability.Immutable] sealed record Saved(Draft Input);
            }
            namespace OldApp { sealed class MutableAttribute : System.Attribute {} }
            """, ("Saved", "IMM002", "Saved.Input (unverified type Orders.Draft)"));

        static MetadataReference Emit(Compilation assembly)
        {
            using var image = new MemoryStream();
            var emission = assembly.Emit(image);
            if (!emission.Success) throw new Exception(string.Join(", ", emission.Diagnostics));
            return MetadataReference.CreateFromImage(image.ToArray());
        }


        Console.WriteLine("PASS immutable defaults (14 compilations)");

        async Task Verify(string name, string assembly, string source, params (string Type, string Id, string Reason)[] expected)
        {
            var model = CSharpSyntaxTree.ParseText(source, path: "Models.cs");
            var input = empty.AddSyntaxTrees(CSharpSyntaxTree.ParseText(assembly, path: "Settings.cs"));
            if (dependency != null) input = input.AddReferences(dependency);
            if (name == "explicit marker in generated part")
                input = input.AddSyntaxTrees(
                    CSharpSyntaxTree.ParseText("[Immutive.Immutability.Immutable] sealed partial class Model {}", path: "Generated.g.cs"),
                    CSharpSyntaxTree.ParseText("sealed partial class Preferred {}", path: "First.cs"));
            if (name == "partial type and generated code")
                input = input.AddSyntaxTrees(
                    CSharpSyntaxTree.ParseText("""
                        // <auto-generated/>
                        sealed partial class Handwritten { public int[] Data { get; } }
                        sealed class Generated { public int N; }
                        """, path: "A.Generated.cs"),
                    CSharpSyntaxTree.ParseText("[Immutive.Immutability.ModelContracts.Mutable] sealed partial class Excluded {}", path: "More.cs"));
            CSharpGeneratorDriver.Create(new Immutive.Immutability.MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
                input.AddSyntaxTrees(model), out var output, out var generated);
            var invalid = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated);
            if (invalid.Any()) throw new Exception($"{name}: {string.Join(", ", invalid)}");
            var results = await output.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync();
            if (results.Length != expected.Length || expected.Any(e => !results.Any(d => d.Id == e.Id &&
                d.Severity == DiagnosticSeverity.Warning && d.Location.SourceTree == model &&
                model.GetText().ToString(d.Location.SourceSpan) == e.Type &&
                d.GetMessage().EndsWith(" at " + e.Reason, StringComparison.Ordinal))))
                throw new Exception($"{name}: expected {string.Join(", ", expected)} got {string.Join(", ", results)}");
        }
    }
}
