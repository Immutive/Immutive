#if NET10_0_OR_GREATER
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Immutive.ValueCollections;

/// <summary>Opt-in, closed-type JSON converters. Both endpoints must agree on comparison policies.</summary>
public static class ValueJsonExtensions
{
    /// <summary>Registers JSON arrays for ValueArray, ValueList and IValueList. The interface reads as ValueArray.</summary>
    public static JsonSerializerOptions AddValueLists<T>(this JsonSerializerOptions options,
        IEqualityComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        comparer ??= EqualityComparer<T>.Default;
        options.Converters.Add(new Sequence<IValueList<T>, T>(x => x.ElementComparer, comparer, x => new ValueArray<T>(x, comparer)));
        options.Converters.Add(new Sequence<ValueArray<T>, T>(x => x.ElementComparer, comparer, x => new ValueArray<T>(x, comparer)));
        options.Converters.Add(new Sequence<ValueList<T>, T>(x => x.ElementComparer, comparer, x => new ValueList<T>(x, comparer)));
        return options;
    }

    /// <summary>Registers one array entry per occurrence for ValueMultiSet and IValueMultiSet.</summary>
    public static JsonSerializerOptions AddValueMultiSets<T>(this JsonSerializerOptions options,
        IEqualityComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        comparer ??= EqualityComparer<T>.Default;
        options.Converters.Add(new Sequence<IValueMultiSet<T>, T>(x => x.ElementComparer, comparer, x => x.ToValueMultiSet(comparer)));
        options.Converters.Add(new Sequence<ValueMultiSet<T>, T>(x => x.ElementComparer, comparer, x => x.ToValueMultiSet(comparer)));
        return options;
    }

    /// <summary>Registers arrays of [key, [elements]] pairs for ValueLookup and IValueLookup.</summary>
    public static JsonSerializerOptions AddValueLookups<TKey, T>(this JsonSerializerOptions options,
        IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<T>? elementComparer = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        keyComparer ??= EqualityComparer<TKey>.Default;
        elementComparer ??= EqualityComparer<T>.Default;
        options.Converters.Add(new Pairs<IValueLookup<TKey, T>, TKey, T>(keyComparer, elementComparer, x => x));
        options.Converters.Add(new Pairs<ValueLookup<TKey, T>, TKey, T>(keyComparer, elementComparer, x => x));
        return options;
    }

    private static void Require(bool valid)
    {
        if (!valid) throw new JsonException("Expected a value collection array with the registered comparison policies.");
    }

    private static JsonTypeInfo<T> Info<T>(JsonSerializerOptions options) => (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));

    private sealed class Sequence<TCollection, T>(Func<TCollection, IEqualityComparer<T>> policy,
        IEqualityComparer<T> expected, Func<List<T>, TCollection> create) : JsonConverter<TCollection>
        where TCollection : class, IEnumerable<T>
    {
        public override TCollection Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            Require(reader.TokenType == JsonTokenType.StartArray);
            var items = new List<T>();
            var info = Info<T>(options);
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray) return create(items);
                items.Add(JsonSerializer.Deserialize(ref reader, info)!);
            }
            throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, TCollection value, JsonSerializerOptions options)
        {
            Require(ReferenceEquals(policy(value), expected));
            var info = Info<T>(options);
            writer.WriteStartArray();
            foreach (var item in value) JsonSerializer.Serialize(writer, item, info);
            writer.WriteEndArray();
        }
    }

    private sealed class Pairs<TCollection, TKey, T>(IEqualityComparer<TKey> keys, IEqualityComparer<T> elements,
        Func<ValueLookup<TKey, T>, TCollection> create) : JsonConverter<TCollection>
        where TCollection : class, IValueLookup<TKey, T>
    {
        public override TCollection Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            Require(reader.TokenType == JsonTokenType.StartArray);
            var builder = new ValueLookupBuilder<TKey, T>(keys, elements);
            var keyInfo = Info<TKey>(options);
            var elementInfo = Info<T>(options);
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray) return create(builder.Build());
                Require(reader.TokenType == JsonTokenType.StartArray && reader.Read());
                var key = JsonSerializer.Deserialize(ref reader, keyInfo);
                Require(!builder.ContainsKey(key!));
                Require(reader.Read() && reader.TokenType == JsonTokenType.StartArray);
                Require(reader.Read() && reader.TokenType != JsonTokenType.EndArray);
                do
                {
                    builder.Add(key!, JsonSerializer.Deserialize(ref reader, elementInfo)!);
                    Require(reader.Read());
                } while (reader.TokenType != JsonTokenType.EndArray);
                Require(reader.Read() && reader.TokenType == JsonTokenType.EndArray);
            }
            throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, TCollection value, JsonSerializerOptions options)
        {
            Require(ReferenceEquals(value.KeyComparer, keys) && ReferenceEquals(value.ElementComparer, elements));
            var keyInfo = Info<TKey>(options);
            var elementInfo = Info<T>(options);
            writer.WriteStartArray();
            foreach (var group in value)
            {
                writer.WriteStartArray();
                JsonSerializer.Serialize(writer, group.Key, keyInfo);
                writer.WriteStartArray();
                foreach (var item in group) JsonSerializer.Serialize(writer, item, elementInfo);
                writer.WriteEndArray();
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
        }
    }
}
#endif
