using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Immutive.ValueCollections.Analyzers;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class EqualityAnalyzerTests
{
    [Theory]
    [InlineData("IValueCollection<int>")]
    [InlineData("IValueSequence<int>")]
    [InlineData("IValueList<int>")]
    [InlineData("IValueStack<int>")]
    [InlineData("IValueQueue<int>")]
    [InlineData("IValueDeque<int>")]
    [InlineData("IValueSet<int>")]
    [InlineData("IValueSortedSet<int>")]
    [InlineData("IValueDictionary<string,int>")]
    [InlineData("IValueSortedDictionary<string,int>")]
    [InlineData("IValueOrderedDictionary<string,int>")]
    [InlineData("IValueMultiMap<string,int>")]
    [InlineData("IValuePriorityQueue<string,int>")]
    public async Task Interface_operators_are_reported(string type)
    {
        var source = $"static class C {{ static bool M({type}? a, {type}? b) => a == b || a != b; }}";
        var diagnostics = await Analyze(source);
        Assert.Equal(new[] {"==","!="}, diagnostics.Select(d=>d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan)));
        Assert.All(diagnostics,d=>{Assert.Equal("VC001",d.Id);Assert.Equal(DiagnosticSeverity.Error,d.Severity);});
    }

    [Theory]
    [InlineData("static bool M(IValueList<int> a, object b) => a == b;")]
    [InlineData("static bool M(IValueList<int> a, IReadOnlyList<int> b) => a != b;")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => (object)a == (object)b;")]
    [InlineData("static bool M<T>(T a,T b) where T:class,IValueList<int> => a == b;")]
    [InlineData("static bool M(ValueArray<int> a,IValueList<int> b) => a == b;")]
    [InlineData("static bool M(IValueList<int> a) => (object)a == (object)(long?)(int?)1;")]
    public async Task Known_collection_through_conversion_or_constraint_is_reported(string method)
    {
        var diagnostic=Assert.Single(await Analyze("static class C { "+method+" }"));
        Assert.Equal("VC001",diagnostic.Id);
    }

    [Theory]
    [InlineData("static bool M(IValueList<int>? a) => a == null || null != a;")]
    [InlineData("static bool M(IValueList<int>? a) => a == default(IValueList<int>) || a is null;")]
    [InlineData("static bool M(ValueArray<int> a, ValueArray<int> b) => a == b || a != b;")]
    [InlineData("static bool M(IValueList<int>? a, IValueList<int>? b) => object.Equals(a,b) || object.ReferenceEquals(a,b);")]
    [InlineData("static bool M(IValueList<int> a,IValueList<int> b) => EqualityComparer<IValueList<int>>.Default.Equals(a,b);")]
    [InlineData("static bool M(IReadOnlyList<int> a, IReadOnlyList<int> b) => a == b;")]
    [InlineData("static bool M(object a, object b) => a != b;")]
    [InlineData("static bool M(int a, int b) => a == b;")]
    [InlineData("static bool M<T>(T a,T b) where T:class => a == b;")]
    public async Task Valid_comparisons_are_not_reported(string method)
        => Assert.Empty(await Analyze("static class C { "+method+" }"));

    [Fact]
    public async Task Custom_interface_inheriting_value_collection_is_detected()
    {
        var source = "interface ICustom : IValueList<int> {} static class C { static bool M(ICustom a,ICustom b) => a==b; }";
        Assert.Equal("VC001",Assert.Single(await Analyze(source)).Id);
    }

    [Fact]
    public async Task Record_generated_value_equality_is_not_reported()
        => Assert.Empty(await Analyze("record Snapshot(IValueList<int> Values); static class C { static bool M(Snapshot a,Snapshot b) => a==b; }"));

    [Theory]
    [InlineData("static bool M<T, U>(T a, T b) where T : class, U where U : IValueList<int> => a == b;")]
    [InlineData("static bool M<T, U, V>(T a, T b) where T : class, U where U : V where V : IValueSet<int> => a != b;")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b, bool choose) => (object)(choose ? a : b) == (object)b;")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => (System.Collections.Immutable.IImmutableList<int>)a == (System.Collections.Immutable.IImmutableList<int>)b;")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => (((a))) == ((b));")]
    public async Task Known_collection_through_constraint_chain_or_standard_interface_cast_is_reported(string method)
        => Assert.Equal("VC001", Assert.Single(await Analyze("static class C { " + method + " }")).Id);

    [Theory]
    [InlineData("static bool M(IValueList<int> a, object b) => (object)(IReadOnlyCollection<int>)(IEnumerable<int>)(IValueList<int>)a == b;")]
    [InlineData("static bool M(object a, IValueSet<int> b) => a != (object)(IEnumerable<int>)(IValueSet<int>)b;")]
    [InlineData("static bool M<T, U, V, W>(T a, T b) where T : class, U, V where U : W where V : W where W : IValueSet<int> => a == b;")]
    public async Task Reference_conversion_chains_and_converging_constraints_keep_known_collection_identity(string method)
        => Assert.Equal("VC001", Assert.Single(await Analyze("static class C { " + method + " }")).Id);

    [Theory]
    [InlineData("static bool M(IReadOnlyList<int> a, object b) => (object)(IReadOnlyCollection<int>)(IEnumerable<int>)a == b;")]
    [InlineData("static bool M<T, U, V, W>(T a, T b) where T : class, U, V where U : W where V : W where W : IReadOnlyList<int> => a == b;")]
    [InlineData("static bool M<T, U>(T a) where T : class, U where U : IValueSet<int> => (object)a == (object?)default(T);")]
    [InlineData("static bool M(IValueList<int> a) => (object)a == (object?)(IReadOnlyList<int>?)default(IValueList<int>);")]
    public async Task Unknown_collection_constraints_and_converted_null_defaults_do_not_warn(string method)
        => Assert.Empty(await Analyze("static class C { " + method + " }"));

    [Fact]
    public async Task User_defined_conversion_to_a_noncollection_does_not_preserve_collection_identity()
    {
        const string source = """
            sealed class Plain { }
            sealed class Collection : IValueCollection<int>
            {
                public int Count => 0;
                public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)Array.Empty<int>()).GetEnumerator();
                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
                public static implicit operator Plain(Collection value) => new Plain();
            }
            static class C
            {
                static bool M(Collection a, Plain b) => (Plain)a == b;
            }
            """;
        Assert.Empty(await Analyze(source));
    }

    [Theory]
    [InlineData("static bool M<T>(T a) where T : class, IValueList<int> => a == default(T);")]
    [InlineData("static bool M(IValueList<int> a) => (object)a == default(object);")]
    [InlineData("static bool M(dynamic a, dynamic b) => a == b;")]
    [InlineData("static bool M(int? a, int? b) => a == b;")]
    [InlineData("static bool M(IValueList<int>? a) => ((a)) == (((null)));")]
    [InlineData("static bool M(System.Collections.Immutable.IImmutableList<int> a, System.Collections.Immutable.IImmutableList<int> b) => a == b;")]
    public async Task Null_dynamic_and_unknown_standard_collection_comparisons_are_not_reported(string method)
        => Assert.Empty(await Analyze("static class C { " + method + " }"));

    [Theory]
    [InlineData("static bool M(NumberCollection a, NumberCollection b) => (object)a == (object)b;")]
    [InlineData("static bool M(NumberCollection a, object b) => (object)a != b;")]
    [InlineData("static bool M<T>(T a, T b) where T : struct, IValueCollection<int> => (object)a == (object)b;")]
    [InlineData("static bool M(NumberCollection? a, NumberCollection? b) => (object?)a != (object?)b;")]
    [InlineData("static bool M<T>(T? a, T? b) where T : struct, IValueCollection<int> => (object?)a == (object?)b;")]
    [InlineData("static bool M(NumberCollection a) => (object)a == (object)default(NumberCollection);")]
    [InlineData("static bool M(NumberCollection a, NumberCollection b) => (IValueCollection<int>)a == (IValueCollection<int>)b;")]
    [InlineData("static bool M(NumberCollection a, NumberCollection b) => (IReadOnlyCollection<int>)a != (IReadOnlyCollection<int>)b;")]
    [InlineData("static bool M(NumberCollection a, NumberCollection b) => (object)(ValueType)a == (object)(ValueType)b;")]
    [InlineData("static bool M(NumberCollection a, NumberCollection b) => (object?)new NumberCollection?(a) != (object?)new NumberCollection?(b);")]
    public async Task Boxing_a_statically_known_value_collection_does_not_hide_reference_comparison(string method)
    {
        var diagnostic = Assert.Single(await Analyze(NumberCollectionSource + " static class C { " + method + " }"));
        Assert.Equal("VC001", diagnostic.Id);
        Assert.Contains(diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan), new[] { "==", "!=" });
    }

    [Theory]
    [InlineData("static bool M(NumberCollection? a) => (object?)a == null || null != (object?)a;")]
    [InlineData("static bool M(NumberCollection? a) => (object?)a == (object?)default(NumberCollection?);")]
    [InlineData("static bool M<T>(T? a) where T : struct, IValueCollection<int> => (object?)a != (object?)default(T?);")]
    [InlineData("static bool M(NumberCollection? a) => (object?)a == (object?)new NumberCollection?();")]
    [InlineData("static bool M(NumberCollection a, NumberCollection b) => object.Equals(a, b) || ReferenceEquals(a, b);")]
    [InlineData("static bool M(NumberCollection a, NumberCollection b) { object left = a; object right = b; return left == right; }")]
    [InlineData("static bool M(int a, int b) => (object)a == (object)b;")]
    [InlineData("static bool M(int? a, int? b) => (object?)a != (object?)b;")]
    [InlineData("static bool M<T>(T a, T b) where T : struct => (object)a == (object)b;")]
    [InlineData("static bool M(NumberCollection a, dynamic b) => (object)a == b;")]
    public async Task Boxing_preserves_null_exemptions_and_does_not_guess_untyped_provenance(string method)
        => Assert.Empty(await Analyze(NumberCollectionSource + " static class C { " + method + " }"));

    [Theory]
    [InlineData("static bool M(IValueList<int> a) => (object)a == (object)(long?)default(int?);")]
    [InlineData("static bool M(IValueList<int> a) => (object)(int?)default(long?) != (object)a;")]
    [InlineData("static bool M(IValueList<int> a) => (object)a == (object)(int?)default(NumberCode?);")]
    public async Task Scalar_nullable_conversions_preserve_known_null(string method)
        => Assert.Empty(await Analyze("enum NumberCode { Zero } static class C { " + method + " }"));

    [Theory]
    [InlineData("static bool M(ConvertibleCollection a, int b) => (int)a == b;")]
    [InlineData("static bool M(ConvertibleCollection a, string b) => (string)a != b;")]
    [InlineData("static bool M(ConvertibleCollection a, object b) => (object)(int)a == b;")]
    [InlineData("static bool M(ConvertibleCollection a, object b) => (object)(string)a != b;")]
    [InlineData("static bool M(ConvertibleCollection a, object b) => (object)(Plain)a == b;")]
    public async Task User_defined_value_conversion_before_boxing_or_reference_cast_ends_collection_provenance(string method)
    {
        const string types = """
            sealed class Plain { }
            readonly struct ConvertibleCollection : IValueCollection<int>
            {
                public int Count => 1;
                public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)new[] { 1 }).GetEnumerator();
                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
                public static explicit operator int(ConvertibleCollection value) => 1;
                public static explicit operator string(ConvertibleCollection value) => "one";
                public static explicit operator Plain(ConvertibleCollection value) => new Plain();
            }
            """;
        Assert.Empty(await Analyze(types + " static class C { " + method + " }"));
    }

    [Theory]
    [InlineData("static bool M((IValueList<int>, int) a, (IValueList<int>, int) b) => a == b;")]
    [InlineData("static bool M((IValueList<int>, int) a, (IValueList<int>, int) b) { return a != b; }")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => (a, 1) == (b, 1);")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => ((a, 1)) != ((b, 1));")]
    [InlineData("static bool M((IValueList<int>, int) a, IValueList<int> b) => a == (b, 1);")]
    [InlineData("static bool M(((IValueList<int>, int), int) a, ((IValueList<int>, int), int) b) => a != b;")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => (Nested: (a, 1), Id: 2) == (Nested: (b, 1), Id: 2);")]
    [InlineData("static bool M((IValueList<int>, int)? a, (IValueList<int>, int)? b) => a == b;")]
    [InlineData("static bool M(((IValueList<int>, int)?, int) a, ((IValueList<int>, int)?, int) b) => a != b;")]
    [InlineData("static bool M<T>((T, int) a, (T, int) b) where T : class, IValueCollection<int> => a == b;")]
    [InlineData("static bool M(NumberCollection a, NumberCollection b) => ((object)a, 1) != ((object)b, 1);")]
    [InlineData("static bool M((int, int, int, int, int, int, int, IValueList<int>) a, (int, int, int, int, int, int, int, IValueList<int>) b) => a == b;")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => new ValueTuple<IValueList<int>, int> { Item1 = a } == new ValueTuple<IValueList<int>, int> { Item1 = b };")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => new ValueTuple<IValueList<int>, int>(a, 1) != new ValueTuple<IValueList<int>, int>(b, 1);")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => ((IValueList<int> Values, int Id))new() { Values = a, Id = 1 } == (b, 1);")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => new ValueTuple<IValueList<int>, int>(null, 1) { Item1 = a } != (b, 1);")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => (null, a) == (b, b);")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => (a, a) != (null, b);")]
    [InlineData("static bool M((int,int,int,int,int,int,int,IValueList<int>) a, (int,int,int,int,int,int,int,IValueList<int>) b) => a == b;")]
    [InlineData("static bool M<T>(T a, T b) where T : class, IValueList<int> => ((1, (object)a), 2) != ((1, (object)b), 2);")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => (new ValueTuple<int, IValueList<int>>(1, a), 0) == ((1, b), 0);")]
    public async Task Tuple_operators_report_reference_equality_in_known_collection_elements(string method)
    {
        var diagnostic = Assert.Single(await Analyze(NumberCollectionSource + " static class C { " + method + " }"));
        Assert.Equal("VC001", diagnostic.Id);
        Assert.Contains(diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan), new[] { "==", "!=" });
    }

    [Theory]
    [InlineData("static readonly bool Same = (A, 1) == (B, 1);")]
    [InlineData("static bool Same => (A, 1) != (B, 1);")]
    [InlineData("static readonly Func<IValueList<int>, IValueList<int>, bool> Same = (a, b) => (a, 1) == (b, 1);")]
    public async Task Tuple_comparisons_are_checked_in_initializers_properties_and_lambdas(string member)
    {
        var source = "static class C { static readonly IValueList<int> A = ValueArray<int>.Empty; " +
            "static readonly IValueList<int> B = ValueArray<int>.Empty; " + member + " }";
        Assert.Equal("VC001", Assert.Single(await Analyze(source)).Id);
    }

    [Theory]
    [InlineData("static bool M((IValueList<int>, int) a, (IValueList<int>, int) b) => ((object, int))a == ((object, int))b;")]
    [InlineData("static bool M((IValueList<int>, int) a, (IValueList<int>, int) b) => ((object, int))((IReadOnlyCollection<int>, int))a != ((object, int))((IReadOnlyCollection<int>, int))b;")]
    [InlineData("static bool M((IValueList<int>, int)? a, (IValueList<int>, int)? b) => ((object, int)?)a == ((object, int)?)b;")]
    [InlineData("static bool M((IValueList<int>, int)? a, (IValueList<int>, int)? b) => ((object, int)?)((IReadOnlyCollection<int>, int)?)a != ((object, int)?)((IReadOnlyCollection<int>, int)?)b;")]
    [InlineData("static bool M(((IValueList<int>, int), int) a, ((IValueList<int>, int), int) b) => (((object, int), int))a == (((object, int), int))b;")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => ((object, int))(a, 1) != ((object, int))(b, 1);")]
    [InlineData("static bool M((NumberCollection, int) a, (NumberCollection, int) b) => ((object, int))a == ((object, int))b;")]
    [InlineData("static bool M((IValueList<int>, int) a, (IValueList<int>, int) b) => ((IReadOnlyCollection<int>, int))a != ((IReadOnlyCollection<int>, int))b;")]
    public async Task Tuple_standard_conversion_chains_preserve_collection_element_provenance(string method)
        => Assert.Equal("VC001", Assert.Single(await Analyze(NumberCollectionSource + " static class C { " + method + " }")).Id);

    [Theory]
    [InlineData("static bool M((NumberCollection, int) a, (NumberCollection, int) b) => ((object, int))((NumberCollection?, int))a == ((object, int))((NumberCollection?, int))b;")]
    [InlineData("static bool M((NumberCollection?, int) a, (NumberCollection?, int) b) => ((object, int))((NumberCollection, int))a != ((object, int))((NumberCollection, int))b;")]
    [InlineData("static bool M<T>((T, int) a, (T, int) b) where T : struct, IValueCollection<int> => ((object, int))((T?, int))a == ((object, int))((T?, int))b;")]
    [InlineData("static bool M((object, int) a, (NumberCollection, int) b) => a != ((object, int))((NumberCollection?, int))b;")]
    [InlineData("static bool M((object, int) a) => a == ((object, int))((NumberCollection?, int))default((NumberCollection, int));")]
    [InlineData("static bool M((IValueList<int>, int) a) => ((object, int))a == ((object, int))((long?, int))((int?)1, 1);")]
    public async Task Tuple_nullable_element_conversions_preserve_collection_provenance(string method)
        => Assert.Equal("VC001", Assert.Single(await Analyze(NumberCollectionSource + " static class C { " + method + " }")).Id);

    [Theory]
    [InlineData("static bool M((NumberCollection?, int) a) => ((object, int))a == ((object, int))default((NumberCollection?, int));")]
    [InlineData("static bool M((NumberCollection?, int) a) => ((object, int))a != ((object, int))(new NumberCollection?(), 1);")]
    [InlineData("static bool M((IValueList<int>, int) a) => ((object, int))a == ((object, int))((long?, int))default((int?, int));")]
    [InlineData("static bool M((IValueList<int>, int) a) => ((object, int))a != ((object, int))((int?, int))default((long?, int));")]
    [InlineData("static bool M((IValueList<int>, int) a) => ((object, int))a == ((object, int))((NumberCode?, int))default((int?, int));")]
    [InlineData("static bool M((IValueList<int>, int) a) => ((object, int))((int?, int))default((NumberCode?, int)) != ((object, int))a;")]
    public async Task Tuple_nullable_element_conversions_preserve_valid_comparisons(string method)
        => Assert.Empty(await Analyze(NumberCollectionSource + " enum NumberCode { Zero } static class C { " + method + " }"));

    [Theory]
    [InlineData("static bool M((object, int) a) => a == ((object, int))((ConvertedCollection?, int))default((int?, int));")]
    [InlineData("static bool M(object a) => a == (object)(ConvertedCollection?)default(int?);")]
    public async Task User_defined_nullable_conversions_can_create_a_nonnull_collection(string method)
    {
        const string source = """
            readonly struct ConvertedCollection : IValueCollection<int>
            {
                public int Count => 1;
                public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)new[] { 1 }).GetEnumerator();
                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
                public static implicit operator ConvertedCollection(int? value) => new ConvertedCollection();
            }
            """;
        Assert.Equal("VC001", Assert.Single(await Analyze(source + " static class C { " + method + " }")).Id);
    }

    [Fact]
    public async Task Tuple_conversion_that_creates_a_collection_from_null_still_reports_reference_equality()
    {
        var source = NumberCollectionSource + """
            sealed class Source
            {
                public static implicit operator NumberCollection(Source value) => new NumberCollection(1);
            }
            static class C
            {
                static bool M((NumberCollection, int) a)
                    => ((object, int))a == ((object, int))((NumberCollection, int))(default(Source), 1);
            }
            """;
        Assert.Equal("VC001", Assert.Single(await Analyze(source)).Id);
    }

    [Theory]
    [InlineData("static bool M((ValueArray<int>, int) a, (ValueArray<int>, int) b) => a == b;")]
    [InlineData("static bool M(ValueArray<int> a, ValueArray<int> b) => (a, 1) != (b, 1);")]
    [InlineData("static bool M((IValueList<int>, int) a) => a == (null, 0);")]
    [InlineData("static bool M((IValueList<int>, int) a) => a != default((IValueList<int>, int));")]
    [InlineData("static bool M((IValueList<int>, int) a) => a == new ValueTuple<IValueList<int>, int>();")]
    [InlineData("static bool M((IValueList<int>, int)? a) => a == default((IValueList<int>, int)?);")]
    [InlineData("static bool M((IValueList<int>, int)? a) => a != null;")]
    [InlineData("static bool M((object, int) a, (object, int) b) => a == b;")]
    [InlineData("static bool M((dynamic, int) a, (dynamic, int) b) => a != b;")]
    [InlineData("static bool M((string, int) a, (string, int) b) => a == b;")]
    [InlineData("static bool M((IValueList<int>, int) a, (IValueList<int>, int) b) => a.Equals(b);")]
    [InlineData("static bool M((IValueList<int>, int) a) => ((object, int))a == ((object, int))default((IValueList<int>, int));")]
    [InlineData("static bool M((IValueList<int>, int) a) => ((object, int))a != ((object, int))(null, 0);")]
    [InlineData("static bool M((IValueList<int>, int)? a) => ((object, int)?)a == ((object, int)?)default((IValueList<int>, int)?);")]
    [InlineData("static bool M(((IValueList<int>, int), int) a) => (((object, int), int))a != (((object, int), int))default(((IValueList<int>, int), int));")]
    [InlineData("static bool M((IValueList<int>, int) a, (IValueList<int>, int) b) => ((ValueArray<int>, int))a == ((ValueArray<int>, int))b;")]
    [InlineData("static bool M(IValueList<int> a) => new ValueTuple<IValueList<int>, int>(null, 1) == (a, 1);")]
    [InlineData("static bool M(IValueList<int> a) => new ValueTuple<IValueList<int>, int> { Item2 = 1 } != (a, 1);")]
    [InlineData("static bool M(IValueList<int> a) => new ValueTuple<IValueList<int>, int> { Item1 = null, Item2 = 1 } == (a, 1);")]
    [InlineData("static bool M(IValueList<int> a, IValueList<int> b) => new ValueTuple<IValueList<int>, int>(a, 1) { Item1 = null } == (b, 1);")]
    [InlineData("static bool M(IValueList<int> a) => new ValueTuple<IValueList<int>, int>(item2: 1, item1: null) != (a, 1);")]
    [InlineData("static bool M(IValueList<int> a) => ((IValueList<int> Values, int Id))new() { Values = null, Id = 1 } == (a, 1);")]
    [InlineData("static bool M((int,int,int,int,int,int,int,IValueList<int>) a) => a == (0,0,0,0,0,0,0,null);")]
    [InlineData("static bool M<T>(T a) where T : class, IValueList<int> => ((1, (object)a), 2) != ((1, (object?)default(T)), 2);")]
    [InlineData("static bool M(IValueList<int> a) => (new ValueTuple<int, IValueList<int>?>(1, null), 0) == ((1, a), 0);")]
    public async Task Tuple_value_operators_nulls_and_unknown_elements_are_not_reported(string method)
        => Assert.Empty(await Analyze("static class C { " + method + " }"));

    [Theory]
    [InlineData("static bool M(Convertible a, int b) => (a, 1) == (b, 1);")]
    [InlineData("static bool M(Convertible a, string b) => (a, 1) != (b, 1);")]
    [InlineData("static bool M(Convertible a, Plain b) => ((Plain)a, 1) == (b, 1);")]
    [InlineData("static bool M((Convertible, int) a, (Plain, int) b) => ((Plain, int))a != b;")]
    [InlineData("static bool M((ValueArray<int>, int)? a, (ValueArray<int>, int)? b) => a == b;")]
    [InlineData("static bool M((Convertible, int) a, (object, int) b) => ((object, int))((int, int))a == b;")]
    [InlineData("static bool M((Convertible, int) a, (object, int) b) => ((object, int))((string, int))a != b;")]
    [InlineData("static bool M((Convertible, int) a, (object, int) b) => ((object, int))((Plain, int))a == b;")]
    [InlineData("static bool M((Convertible, int)? a, (object, int)? b) => ((object, int)?)((int, int)?)a != b;")]
    [InlineData("static bool M(((Convertible, int), int) a, ((object, int), int) b) => (((object, int), int))(((Plain, int), int))a == b;")]
    public async Task Tuple_binding_preserves_selected_user_defined_operators_and_value_conversions(string method)
    {
        const string types = """
            sealed class Plain { }
            readonly struct Convertible : IValueCollection<int>
            {
                public int Count => 1;
                public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)new[] { 1 }).GetEnumerator();
                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
                public static implicit operator int(Convertible value) => 1;
                public static implicit operator string(Convertible value) => "one";
                public static implicit operator Plain(Convertible value) => new Plain();
            }
            """;
        Assert.Empty(await Analyze(types + " static class C { " + method + " }"));
    }

    [Fact]
    public async Task Analyzer_without_runtime_reference_is_inactive()
        => Assert.Empty(await Analyze("static class C { static bool M(object a, object b) => a == b; }", includeRuntimeReference: false));

    [Fact]
    public async Task Incomplete_generic_constraints_do_not_crash_analysis()
    {
        var diagnostics = await Analyze(
            "static class C { static bool M<T, U>(T a, T b) where T : class, U where U : T, IValueList<int> => a == b; }",
            allowCompilerErrors: true);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == "AD0001");
    }

    [Theory]
    [InlineData("static class C { static bool M(IValueList<int> a) => a == ; }")]
    [InlineData("static class C { static bool M(IValueList<int> a, Missing b) => a == b; }")]
    [InlineData("static class C { static bool M<T, U>(T a, T b) where T : class, U where U : Missing => a == b; }")]
    [InlineData("static class C { static bool M<T>(T a, T b) where T : struct, Nullable<T> => (object)a == (object)b; }")]
    [InlineData("static class C { static bool M<T, U>(T a, T b) where T : struct, U where U : struct, Nullable<T> => (object)a != (object)b; }")]
    [InlineData("static class C { static bool M(IValueList<int> a) => (a, 1) == (, 1); }")]
    [InlineData("static class C { static bool M(IValueList<int> a) => (a, 1) == ; }")]
    [InlineData("static class C { static bool M((IValueList<int>, int) a, (Missing, int) b) => a == b; }")]
    public async Task Ordinary_incomplete_editor_sources_do_not_crash_analysis(string source)
    {
        var diagnostics = await Analyze(source, allowCompilerErrors: true);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == "AD0001");
    }

    [Theory]
    [InlineData("IValueList<int> a", "a.Add(1)")]
    [InlineData("ValueList<int> a", "a.SetItem(0, 1)")]
    [InlineData("ValueArray<int> a", "a.SetItem(0, 1)")]
    [InlineData("IValueSet<int> a", "a.Union(new[] { 1 })")]
    [InlineData("IValueSortedSet<int> a", "a.Clear()")]
    [InlineData("IValueDictionary<string,int> a", "a.SetItem(\"key\", 1)")]
    [InlineData("IValueSortedDictionary<string,int> a", "a.Remove(\"key\")")]
    [InlineData("IValueOrderedDictionary<string,int> a", "a.RemoveAt(0)")]
    [InlineData("IValueStack<int> a", "a.Push(1)")]
    [InlineData("IValueQueue<int> a", "a.Enqueue(1)")]
    [InlineData("ValueDeque<int> a", "a.AddFirst(1)")]
    [InlineData("ValueMultiMap<string,int> a", "a.Add(\"key\", 1)")]
    [InlineData("ValuePriorityQueue<int,int> a", "a.Enqueue(1, 2)")]
    [InlineData("IValueList<int> a", "a.AddRange(new[] { 1 })")]
    [InlineData("IValueList<int> a", "a.Insert(0, 1)")]
    [InlineData("IValueList<int> a", "a.InsertRange(0, new[] { 1 })")]
    [InlineData("IValueList<int> a", "a.Remove(1)")]
    [InlineData("IValueList<int> a", "a.RemoveAll(x => x == 1)")]
    [InlineData("IValueList<int> a", "a.RemoveRange(0, 1)")]
    [InlineData("IValueList<int> a", "a.Replace(1, 2, null)")]
    [InlineData("IValueSet<int> a", "a.Intersect(new[] { 1 })")]
    [InlineData("IValueSet<int> a", "a.Except(new[] { 1 })")]
    [InlineData("IValueSet<int> a", "a.SymmetricExcept(new[] { 1 })")]
    [InlineData("IValueDictionary<string,int> a", "a.SetItems(new[] { new KeyValuePair<string,int>(\"key\", 1) })")]
    [InlineData("IValueDictionary<string,int> a", "a.Update(\"key\", x => x + 1)")]
    [InlineData("IValueStack<int> a", "a.Pop()")]
    [InlineData("IValueStack<int> a", "a.PushRange(new[] { 1 })")]
    [InlineData("IValueQueue<int> a", "a.Dequeue()")]
    [InlineData("IValueQueue<int> a", "a.EnqueueRange(new[] { 1 })")]
    [InlineData("ValueDeque<int> a", "a.AddLast(1)")]
    [InlineData("ValueDeque<int> a", "a.RemoveFirst()")]
    [InlineData("ValueDeque<int> a", "a.RemoveLast()")]
    [InlineData("ValueMultiMap<string,int> a", "a.RemoveKey(\"key\")")]
    [InlineData("IValueList<int> a", "ValueCollectionExtensions.Remove(a, 1)")]
    public async Task Discarded_immutable_updates_are_reported_as_errors(string argument, string expression)
    {
        var diagnostic = Assert.Single(await Analyze($"static class C {{ static void M({argument}) {{ {expression}; }} }}"));
        Assert.Equal("VC002", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(expression, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    [Theory]
    [InlineData("new ValueList<int>(new[] { 1 }) { 2 }", "2")]
    [InlineData("new ValueSet<int>(Array.Empty<int>()) { 1 + 2 }", "1 + 2")]
    [InlineData("new ValueDictionary<string, int>(Array.Empty<KeyValuePair<string, int>>()) { { \"key\", 1 } }", "{ \"key\", 1 }")]
    [InlineData("new C { Items = { 42 } }", "42")]
    public async Task Initializer_reports_the_element_whose_implicit_Add_loses_its_snapshot(string expression, string element)
    {
        var diagnostic = Assert.Single(await Analyze($$"""
            class C
            {
                public IValueList<int> Items { get; } = ValueList<int>.Empty;
                static object Create() => {{expression}};
            }
            """));
        Assert.Equal("VC002", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(element, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        Assert.Contains("Add", diagnostic.GetMessage());
        Assert.Contains("collection initializer", diagnostic.GetMessage());
        Assert.Contains("constructor", diagnostic.GetMessage());
    }

    [Fact]
    public async Task Fixing_one_initializer_element_leaves_the_other_error_in_place()
    {
        static Task<Diagnostic[]> Check(string expression)
            => Analyze($"class C {{ static ValueList<int> Create() => {expression}; }}");

        var errors = await Check("new(new[] { 1 }) { 2, 3 }");
        Assert.Equal(["2", "3"], errors.Select(d => d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan)));
        var remaining = Assert.Single(await Check("new(new[] { 1, 2 }) { 3 }"));
        Assert.Equal("VC002", remaining.Id);
        Assert.Equal("3", remaining.Location.SourceTree!.GetText().ToString(remaining.Location.SourceSpan));
        Assert.Empty(await Check("new(new[] { 1, 2, 3 })"));
        Assert.Empty(await Check("[1, 2, 3]"));
    }

    [Fact]
    public async Task Initializers_that_mutate_or_keep_the_returned_snapshot_are_valid()
        => Assert.Empty(await Analyze("""
            static class Extensions
            {
                public static ValueList<int> Add(this ValueList<int> values, string text) => values.Add(text.Length);
            }
            class C : List<int>
            {
                public new IValueList<int> Add(int value) { base.Add(value); return this.ToValueList(); }
                static void Create(ValueList<int> values)
                {
                    _ = new C { 1 };
                    _ = new List<ValueList<int>> { values.Add(2) };
                    _ = new ValueListBuilder<int> { 1, 2 }.Build();
                    _ = new ValueList<int>(new[] { 1 }) { "external" };
                    _ = new ValueList<int>(new[] { 1 }) { };
                    values = values.SetItem(0, 2);
                    _ = values.SetItem(0, 3);
                }
            }
            """));

    [Theory]
    [InlineData("static void M(IValueList<int> a) { a = a.Add(1); }")]
    [InlineData("static void M(IValueList<int> a) { _ = a.Add(1); }")]
    [InlineData("static IValueList<int> M(IValueList<int> a) => a.Add(1);")]
    [InlineData("static void M(IValueList<int> a) { Console.WriteLine(a.Add(1)); }")]
    [InlineData("static void M(ValueListBuilder<int> a) { a.Add(1); a.Clear(); }")]
    [InlineData("static void M(List<int> a) { a.Add(1); a.Clear(); }")]
    [InlineData("static void M(IValueList<int> a) { a.Contains(1); }")]
    [InlineData("static void M(IValueStack<IValueList<int>> a) { a.Peek(); }")]
    [InlineData("static void M(System.Collections.Immutable.IImmutableList<int> a) { a.Add(1); }")]
    public async Task Used_updates_and_non_update_calls_are_not_reported(string method)
        => Assert.Empty(await Analyze("static class C { " + method + " }"));

    [Fact]
    public async Task Discarded_conditional_update_is_reported_only_for_result()
    {
        var diagnostic = Assert.Single(await Analyze("static class C { static void M(IValueList<int>? a) { a?.Add(1); } }"));
        Assert.Equal("VC002", diagnostic.Id);
        Assert.Empty(await Analyze("static class C { static void M(IValueList<int>? a) { _ = a?.Add(1); a?.Add(1).Contains(1); } }"));
    }

    [Theory]
    [InlineData("ValueLookup<int, int>?[]? a", "a?[0]?.RemoveKey(1)", "VC002")]
    [InlineData("int[]? a", "a?.ToValueMultiSet()?.Add(1)", "VC002")]
    [InlineData("ValueMultiSetBuilder<int>?[]? a", "a?[0]?.Build()", "VC003")]
    [InlineData("int[]?[]?[]? a", "a?[0]?[0]?.ToValueLookup(x => x)", "VC003")]
    public async Task Only_the_final_discarded_result_of_conditional_chains_is_reported(
        string argument, string expression, string id)
    {
        var diagnostic = Assert.Single(await Analyze($"static class C {{ static void M({argument}) {{ {expression}; }} }}"));
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [Fact]
    public async Task Conditional_chain_results_can_be_consumed_or_explicitly_discarded()
    {
        Assert.Empty(await Analyze("""
            static class C
            {
                static void M(int[]?[]? a)
                {
                    _ = a?[0]?.ToValueMultiSet()?.Add(1);
                    a?[0]?.ToValueMultiSet()?.Add(1)?.Contains(1);
                    Console.WriteLine(a?[0]?.ToValueLookup(x => x));
                }
            }
            """));
    }

    [Fact]
    public async Task Out_value_and_user_extensions_are_not_reported()
    {
        Assert.Empty(await Analyze("static class C { static void M(IValueDictionary<int,int> a) { a.GetOrAdd(1, x => x, out var v); Console.WriteLine(v); } }"));
        Assert.Empty(await Analyze("static class Extensions { internal static IValueList<int> Add(this IValueList<int> a, string b) => a; } static class C { static void M(IValueList<int> a) { a.Add(\"x\"); } }"));
    }

    [Fact]
    public async Task Unrelated_named_method_is_not_reported()
        => Assert.Empty(await Analyze("static class C { static IValueList<int> Add(IValueList<int> a) => a; static void M(IValueList<int> a) { Add(a); } }"));

    [Theory]
    [InlineData("ValueListBuilder<int> a", "a.Build()")]
    [InlineData("ValueSetBuilder<int> a", "a.Build()")]
    [InlineData("ValueDictionaryBuilder<int,int> a", "a.Build()")]
    [InlineData("ValueOrderedDictionaryBuilder<int,int> a", "a.Build()")]
    [InlineData("ValueStackBuilder<int> a", "a.Build()")]
    [InlineData("ValueQueueBuilder<int> a", "a.Build()")]
    [InlineData("ValueDequeBuilder<int> a", "a.Build()")]
    [InlineData("ValueMultiMapBuilder<int,int> a", "a.Build()")]
    [InlineData("ValuePriorityQueueBuilder<int,int> a", "a.Build()")]
    [InlineData("ValueListBuilder<int> a", "a.ToValueList()")]
    [InlineData("ValueListBuilder<int> a", "a.ToValueArray()")]
    [InlineData("IEnumerable<int> a", "a.ToValueList()")]
    [InlineData("IEnumerable<int> a", "ValueCollectionExtensions.ToValueArray(a)")]
    [InlineData("IEnumerable<int> a", "a.ToValueDeque()")]
    [InlineData("IValueList<int> a", "a.ToBuilder()")]
    [InlineData("IValueDeque<int> a", "a.ToBuilder()")]
    [InlineData("int[] a", "ValueCollectionFactories.CreateValueArray<int>(a)")]
    [InlineData("int[] a", "SpecializedFactories.CreateDeque<int>(a)")]
    [InlineData("IEnumerable<int> a", "a.ToValueStack()")]
    [InlineData("IEnumerable<int> a", "a.ToValueQueue()")]
    [InlineData("IEnumerable<int> a", "a.ToValueSet()")]
    [InlineData("IEnumerable<int> a", "a.ToValueHashSet()")]
    [InlineData("IEnumerable<int> a", "a.ToValueSortedSet()")]
    [InlineData("IEnumerable<int> a", "a.ToValueFrozenSet()")]
    [InlineData("IEnumerable<KeyValuePair<int,int>> a", "a.ToValueDictionary()")]
    [InlineData("IEnumerable<KeyValuePair<int,int>> a", "a.ToValueHashDictionary()")]
    [InlineData("IEnumerable<KeyValuePair<int,int>> a", "a.ToValueSortedDictionary()")]
    [InlineData("IEnumerable<KeyValuePair<int,int>> a", "a.ToValueSortedArrayDictionary()")]
    [InlineData("IEnumerable<KeyValuePair<int,int>> a", "a.ToValueFrozenDictionary()")]
    [InlineData("IEnumerable<KeyValuePair<int,int>> a", "a.ToValueOrderedDictionary()")]
    [InlineData("IEnumerable<KeyValuePair<int,int>> a", "a.ToValueMultiMap()")]
    [InlineData("IEnumerable<int> a", "a.ToValueLookup(x => x)")]
    [InlineData("int[] a", "ValueLookup.ToValueLookup(a, x => x, x => x.ToString())")]
    [InlineData("IEnumerable<int>? a", "a?.ToValueMultiSet()")]
    [InlineData("IEnumerable<int> a", "a.SelectToValueArray(x => x.ToString())")]
    [InlineData("int[] a", "ValueMultiSet.Create<int>(a)")]
    [InlineData("int[] a", "ValueMultiSet.CreateInterface<int>(a)")]
    [InlineData("ValueLookupBuilder<int, int> a", "a.Build()")]
    [InlineData("ValueMultiSetBuilder<int>? a", "a?.Build()")]
    [InlineData("IEnumerable<(int Element,int Priority)> a", "a.ToValuePriorityQueue()")]
    [InlineData("int[] a", "ValueCollectionFactories.CreateIValueList<int>(a)")]
    [InlineData("ValueListBuilder<int>? a", "a?.Build()")]
    public async Task Discarded_snapshot_or_builder_creation_is_an_error(string argument, string expression)
    {
        var diagnostic = Assert.Single(await Analyze($"static class C {{ static void M({argument}) {{ {expression}; }} }}"));
        Assert.Equal("VC003", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(expression, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    [Theory]
    [InlineData("static void M(ValueListBuilder<int> a) { _ = a.Build(); }")]
    [InlineData("static IValueList<int> M(ValueListBuilder<int> a) => a.Build();")]
    [InlineData("static void M(IValueList<int> a) { a.ToBuilder().Add(1); }")]
    [InlineData("static void M(ValueListBuilder<int> a) { a.MoveToImmutable(); }")]
    [InlineData("static void M(int[] a) { ValueArray<int>.UnsafeMoveFrom(ref a); }")]
    [InlineData("static void M(IValueList<int> a) { _ = a.ToValueArray(); }")]
    [InlineData("static void M(ValueListBuilder<int>? a) { _ = a?.Build(); }")]
    [InlineData("static void M(ValueLookupBuilder<int, int> a) { a.Add(1, 2); _ = a.Build(); }")]
    [InlineData("static void M(ValueMultiSetBuilder<int> a) { a.AddRange(new[] { 1 }); _ = a.Build(); }")]
    [InlineData("static void M(int[] a) { _ = a.ToValueLookup(x => x); _ = a.ToValueMultiSet(); }")]
    [InlineData("static int M(int[] a) => a.SelectToValueArray(x => x).Count;")]
    [InlineData("static void M(int[] a) { _ = ValueMultiSet.Create<int>(a); _ = ValueMultiSet.CreateInterface<int>(a); }")]
    [InlineData("static IValueList<int> Build(IValueList<int> a) => a; static void M(IValueList<int> a) { Build(a); }")]
    public async Task Used_creation_and_side_effecting_operations_are_not_reported(string method)
        => Assert.Empty(await Analyze("static class C { " + method + " }"));

    [Theory]
    [InlineData("IValueList<int> a", "a.Add(1)", "VC002")]
    [InlineData("ValueListBuilder<int> a", "a.Build()", "VC003")]
    public async Task Void_lambda_requires_explicit_discard_for_ignored_result(string argument, string expression, string id)
    {
        var diagnostic = Assert.Single(await Analyze($"static class C {{ static Action M({argument}) => () => {expression}; }}"));
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Empty(await Analyze($"static class C {{ static Action M({argument}) => () => _ = {expression}; }}"));
    }

    [Fact]
    public async Task External_creation_extension_is_not_reported()
        => Assert.Empty(await Analyze("static class Extensions { internal static IValueList<int> ToValueList(this IValueList<int> a, string mode) => a; } static class C { static void M(IValueList<int> a) { a.ToValueList(\"x\"); } }"));

    private const string NumberCollectionSource = """
        readonly struct NumberCollection : IValueCollection<int>
        {
            public NumberCollection(int item) => Item = item;
            public int Item { get; }
            public int Count => 1;
            public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)new[] { Item }).GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }
        """;

    private static async Task<Diagnostic[]> Analyze(string source, bool includeRuntimeReference = true, bool allowCompilerErrors = false)
    {
        var imports = "using System; using System.Collections.Generic;\n" +
            (includeRuntimeReference ? "using Immutive.ValueCollections;\n" : "");
        var tree=CSharpSyntaxTree.ParseText(imports+source,
            new CSharpParseOptions(LanguageVersion.Preview));
        var runtimePath = typeof(IValueList<int>).Assembly.Location;
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => !string.Equals(Path.GetFileName(path), Path.GetFileName(runtimePath), StringComparison.OrdinalIgnoreCase));
        if (includeRuntimeReference) paths = paths.Append(runtimePath);
        var refs=paths.Distinct()
            .Select(path=>MetadataReference.CreateFromFile(path));
        var compilation=CSharpCompilation.Create("EqualityAnalyzerContract",[tree],refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable));
        if (!allowCompilerErrors)
            Assert.DoesNotContain(compilation.GetDiagnostics(),d=>d.Severity==DiagnosticSeverity.Error);
        var diagnostics=await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ValueCollectionEqualityAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
        return diagnostics.OrderBy(d=>d.Location.SourceSpan.Start).ToArray();
    }
}
