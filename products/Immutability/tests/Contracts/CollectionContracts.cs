using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Text;

internal static class CollectionContracts
{
    private const int Verified = 0, Unknown = 1, Mutable = 2;

    internal static IEnumerable<(CSharpCompilation Input, Dictionary<string, int> Expected)> Groups(CSharpCompilation empty)
    {
        CSharpCompilation Parse(string text) => empty.AddSyntaxTrees(CSharpSyntaxTree.ParseText(text));

        var models = new StringBuilder("""
            using System;
            using System.Collections.Immutable;
            using Immutive.Immutability;
            """).AppendLine();
        var expected = new Dictionary<string, int>();
        foreach (var name in new[] { "ImmutableArray", "ImmutableList", "ImmutableHashSet", "ImmutableSortedSet",
                     "ImmutableQueue", "ImmutableStack", "IImmutableList", "IImmutableSet", "IImmutableQueue",
                     "IImmutableStack", "ImmutableDictionary", "ImmutableSortedDictionary", "IImmutableDictionary" })
        {
            var key = name.EndsWith("Dictionary", StringComparison.Ordinal) ? "string, " : "";
            models.AppendLine($"[Immutable] sealed record Safe{name}({name}<{key}int> Items);");
            models.AppendLine($"[Immutable] sealed record Unsafe{name}({name}<{key}int[]> Items);");
            expected.Add("Safe" + name, Verified);
            expected.Add("Unsafe" + name, Mutable);
            if (name is "ImmutableArray" or "ImmutableList" or "ImmutableHashSet" or "ImmutableSortedSet"
                    or "ImmutableDictionary" or "ImmutableSortedDictionary")
            {
                models.AppendLine($"[Immutable] sealed record Build{name}({name}<{key}int>.Builder Items);");
                expected.Add("Build" + name, Mutable);
            }
        }
        yield return (Parse(models.ToString()), expected);

        yield return (Parse("""
            using System;
            using System.Collections.Immutable;
            using Immutive.Immutability;
            [Immutable] sealed record Key(IImmutableDictionary<Uri, int> Items);
            [Immutable] sealed record Value(ImmutableDictionary<int, Uri> Items);
            [Immutable] sealed record BadKey(ImmutableSortedDictionary<int[], Uri> Items);
            [Immutable] sealed record BadValue(IImmutableDictionary<Uri, ImmutableList<int[]>> Items);
            [Immutable] sealed record Open<T>(IImmutableQueue<T> Items);
            [Immutable] sealed record NestedMap(ImmutableDictionary<string, IImmutableQueue<Uri>> Items);
            [Immutable] sealed record Tree(IImmutableList<Tree> Children);
            [Immutable] sealed record Cycle(ImmutableStack<Cycle> Nodes, int[] Data);
            [Immutable] sealed record UncheckedCycle(ImmutableQueue<UncheckedCycle> Nodes, Uri Data);
            """), new()
        {
            ["Key"] = Unknown, ["Value"] = Unknown, ["BadKey"] = Mutable, ["BadValue"] = Mutable,
            ["Open"] = Unknown, ["NestedMap"] = Unknown, ["Tree"] = Verified, ["Cycle"] = Mutable,
            ["UncheckedCycle"] = Unknown
        });

        // A type with the framework's full metadata name in the consuming assembly is still untrusted.
        yield return (Parse("""
            using Immutive.Immutability;
            namespace System.Collections.Immutable { public interface IImmutableList<T> {} }
            [Immutable] sealed record Shadow(System.Collections.Immutable.IImmutableList<int> Items);
            """), new() { ["Shadow"] = Unknown });

        yield return (Parse("""
            using System;
            using Immutive.Immutability;
            [AssumeImmutable] interface IView<T> {}
            [AssumeImmutable] class Box<T> { public int[] MutableImplementation = []; }
            [AssumeImmutable] struct Pair<T, U> {}
            sealed class View : IView<int> {}
            sealed class Child : Box<int> {}
            class Outer<T>
            {
                [AssumeImmutable] public class Inner<U> {}
                [AssumeImmutable] public class Leaf {}
            }
            [Immutable] sealed record Safe(IView<string> View, Box<int> Box, Pair<string, int> Pair);
            [Immutable] sealed record Implementation(View Data);
            [Immutable] sealed record Derived(Child Data);
            [Immutable] sealed record BadView(IView<int[]> Data);
            [Immutable] sealed record UnknownBox(Box<Uri> Data);
            [Immutable] sealed record BadPair(Pair<Uri, byte[]> Data);
            [Immutable] sealed record OuterArray(Outer<int[]>.Leaf Data);
            [Immutable] sealed record OuterUnknown(Outer<Uri>.Inner<int> Data);
            [Immutable] sealed record InnerArray(Outer<Uri>.Inner<int[]> Data);
            [Immutable] sealed record Nested(Outer<int>.Inner<string> Data);
            [Immutable, AssumeImmutable] sealed record Checked(int[] Data);
            [Immutable] sealed record CheckedTransit(Checked Data);
            """), new()
        {
            ["Safe"] = Verified, ["Implementation"] = Unknown, ["Derived"] = Unknown, ["BadView"] = Mutable,
            ["UnknownBox"] = Unknown, ["BadPair"] = Mutable, ["OuterArray"] = Mutable,
            ["OuterUnknown"] = Unknown, ["InnerArray"] = Mutable, ["Nested"] = Verified,
            ["Checked"] = Mutable, ["CheckedTransit"] = Mutable
        });

        // Compile the dependency separately. Its identically named attribute is not the consumer's marker.
        var library = Parse("""
            namespace Immutive.Immutability { internal sealed class AssumeImmutableAttribute : System.Attribute {} }
            namespace Partner
            {
                public class Box<T> {}
                public class Closed<T> {}
                public class External {}
                public class Child : External {}
                public class Other {}
                [Immutive.Immutability.AssumeImmutable] public class Spoof {}
            }
            """).WithAssemblyName("Partner");
        using var image = new MemoryStream();
        var result = library.Emit(image);
        if (!result.Success) throw new Exception(string.Join(Environment.NewLine, result.Diagnostics));
        var reference = MetadataReference.CreateFromImage(image.ToArray());
        yield return (Parse("""
            using System;
            using System.Collections.Generic;
            using Immutive.Immutability;
            using Partner;
            [assembly: AssumeImmutable(typeof(External))]
            [assembly: AssumeImmutable(typeof(Box<>))]
            [assembly: AssumeImmutable(typeof(Closed<string>))]
            [assembly: AssumeImmutable(typeof(Closed<int[]>))]
            [assembly: AssumeImmutable(typeof(List<>))]
            [assembly: AssumeImmutable(typeof(int[]))]
            [assembly: AssumeImmutable(typeof(Inspected))]
            [assembly: Fake.AssumeImmutable(typeof(Other))]
            namespace Fake { sealed class AssumeImmutableAttribute(Type type) : Attribute {} }
            [Fake.AssumeImmutable(typeof(int))] sealed class FakeMarker {}
            [Immutable] sealed record Trusted(External Data, Box<int> Open, Closed<string> Closed);
            [Immutable] sealed record Subtype(Child Data);
            [Immutable] sealed record Unmatched(Closed<int> Data);
            [Immutable] sealed record OpenArray(Box<int[]> Data);
            [Immutable] sealed record ClosedArray(Closed<int[]> Data);
            [Immutable] sealed record UnknownArg(Box<Uri> Data);
            [Immutable] sealed record KnownMutable(List<int> Data);
            [Immutable] sealed record ArrayCase(int[] Data);
            [Immutable] sealed record Inspected(int[] Data);
            [Immutable] sealed record FakeAssembly(Other Data);
            [Immutable] sealed record FakeLocal(FakeMarker Data);
            [Immutable] sealed record FakeExternal(Spoof Data);
            """).AddReferences(reference), new()
        {
            ["Trusted"] = Verified, ["Subtype"] = Unknown, ["Unmatched"] = Unknown,
            ["OpenArray"] = Mutable, ["ClosedArray"] = Mutable, ["UnknownArg"] = Unknown,
            ["KnownMutable"] = Mutable, ["ArrayCase"] = Mutable, ["Inspected"] = Mutable,
            ["FakeAssembly"] = Unknown, ["FakeLocal"] = Unknown, ["FakeExternal"] = Unknown
        });

        // A new compilation must not reuse the previous consumer's assembly-level opt-in.
        yield return (Parse("""
            using Immutive.Immutability;
            [Immutable] sealed record Unapproved(Partner.Box<int> Data);
            """).AddReferences(reference), new() { ["Unapproved"] = Unknown });

        static string Nested(int count, string element = "int") => string.Concat(Enumerable.Repeat("ImmutableList<", count)) +
            element + new string('>', count);
        yield return (Parse($$"""
            using System.Collections.Immutable;
            using Immutive.Immutability;
            [Immutable] sealed record WithinLimit({{Nested(62)}} Data);
            [Immutable] sealed record AtLimit({{Nested(63)}} Data);
            [Immutable] sealed record LimitAndArray({{Nested(63)}} Data, int[] Items);
            [Immutable] sealed record ShallowAlias({{Nested(62, "ImmutableArray<byte[]>")}} Data, ImmutableArray<byte[]> Alias);
            """), new()
        {
            ["WithinLimit"] = Verified, ["AtLimit"] = Unknown, ["LimitAndArray"] = Mutable, ["ShallowAlias"] = Mutable
        });

        // Each path constructs a distinct closed node type without thousands of source declarations.
        // Node11 occupies 2^12 - 1 slots. Full is the 4,096th. Alias reaches a known child by a shorter path.
        var tree = new StringBuilder("""
            using Immutive.Immutability;
            class Left<T> {}
            class Right<T> {}
            [Immutable] sealed class Node0<T> {}
            [Immutable] sealed record Full(Node11<int> Root, Node10<Left<int>> Alias);
            [Immutable] sealed record Overflow(Full Root);
            """).AppendLine();
        var limits = new Dictionary<string, int> { ["Node0"] = Verified, ["Full"] = Verified, ["Overflow"] = Unknown };
        for (var n = 1; n <= 11; n++)
        {
            tree.AppendLine($$"""
                [Immutable] sealed class Node{{n}}<T>
                {
                    public Node{{n - 1}}<Left<T>> A { get; }
                    public Node{{n - 1}}<Right<T>> B { get; }
                }
                """);
            limits.Add("Node" + n, Verified);
        }
        yield return (Parse(tree.ToString()), limits);

        // Every substitution is distinct even though the definition is recursive.
        yield return (Parse("""
            using Immutive.Immutability;
            sealed class Pair<TLeft, TRight> { }
            [Immutable] sealed class Expanding<T> { public Expanding<Pair<T, T>> Next { get; } }
            [Immutable] sealed record HigherPriority(Expanding<int> Deep, byte[] Buffer);
            """), new() { ["Expanding"] = Unknown, ["HigherPriority"] = Mutable });

        // A local namesake must not hide the framework collection reached through an extern alias.
        var core = empty.GetSpecialType(SpecialType.System_Object).ContainingAssembly;
        var referenceToCore = empty.GetMetadataReference(core)!;
        var substitute = Parse("namespace System.Collections.Generic { public sealed class List<T> {} }")
            .WithAssemblyName("System.Collections").ToMetadataReference(aliases: ["Other"]);
        yield return (Parse("""
            extern alias Framework;
            extern alias Other;
            using Immutive.Immutability;
            using Collections = Framework::System.Collections.Generic;
            [assembly: AssumeImmutable(typeof(Collections.List<>))]
            [assembly: AssumeImmutable(typeof(Other::System.Collections.Generic.List<string>))]
            [assembly: AssumeImmutable(typeof(Other::System.Collections.Generic.List<byte[]>))]
            namespace System.Collections.Generic
            {
                public sealed class List<T> {}
                public sealed class Dictionary<TKey, TValue> {}
            }
            [Immutable] sealed record AliasedList(Collections.List<int> Items);
            [Immutable] sealed record AliasedDictionary(Collections.Dictionary<int, int> Items);
            [Immutable] sealed record LocalList(System.Collections.Generic.List<int> Items);
            [Immutable] sealed record OtherList(Other::System.Collections.Generic.List<int> Items);
            [Immutable] sealed record OtherTrusted(Other::System.Collections.Generic.List<string> Items);
            [Immutable] sealed record OtherArray(Other::System.Collections.Generic.List<byte[]> Items);
            """).AddReferences(substitute)
                .ReplaceReference(referenceToCore, referenceToCore.WithAliases(["global", "Framework"])),
            new()
            {
                ["AliasedList"] = Mutable, ["AliasedDictionary"] = Mutable, ["LocalList"] = Unknown,
                ["OtherList"] = Unknown, ["OtherTrusted"] = Verified, ["OtherArray"] = Mutable
            });

        // Also reject an unsigned dependency with the framework assembly's simple name.
        var consumer = empty.RemoveReferences(empty.References.Where(
            r => Path.GetFileName(r.Display) == "System.Collections.Immutable.dll"));
        var replacement = consumer.WithAssemblyName("System.Collections.Immutable")
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText("""
                namespace System.Collections.Immutable;
                public sealed class ImmutableList<T> { public int[] Data; }
                """));
        using var replacementImage = new MemoryStream();
        var emit = replacement.Emit(replacementImage);
        if (!emit.Success) throw new Exception(string.Join(Environment.NewLine, emit.Diagnostics));
        yield return (consumer.AddReferences(MetadataReference.CreateFromImage(replacementImage.ToArray()))
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText("""
                using Immutive.Immutability;
                [Immutable] sealed record DifferentAssembly(System.Collections.Immutable.ImmutableList<int> Items);
                """)), new() { ["DifferentAssembly"] = Unknown });
    }
}
