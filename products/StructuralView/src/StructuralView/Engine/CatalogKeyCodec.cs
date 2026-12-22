using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace Immutive.StructuralView.Engine;

internal abstract class CatalogKeyCodec
{
    internal abstract Type KeyType { get; }
    internal abstract string Id { get; }
    internal abstract int Version { get; }

    internal void Validate(StructureSelectionKey token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if(!StringComparer.Ordinal.Equals(Id,token.CodecId)||Version!=token.Version)
            throw new NotSupportedException("Unknown or incompatible key codec.");
        ArgumentNullException.ThrowIfNull(token.Payload);
    }

    internal abstract StructureSelectionKey Encode(object key);
    internal abstract object Decode(StructureSelectionKey token);

    internal static CatalogKeyCodec? Standard(Type type)
        => type==typeof(string)?StringCodec:
           type==typeof(Guid)?GuidCodec:
           type==typeof(byte)?Integer<byte>.Codec:
           type==typeof(sbyte)?Integer<sbyte>.Codec:
           type==typeof(short)?Integer<short>.Codec:
           type==typeof(ushort)?Integer<ushort>.Codec:
           type==typeof(int)?Integer<int>.Codec:
           type==typeof(uint)?Integer<uint>.Codec:
           type==typeof(long)?Integer<long>.Codec:
           type==typeof(ulong)?Integer<ulong>.Codec:
           (type.IsEnum || Nullable.GetUnderlyingType(type)?.IsEnum == true)
               ? EnumKeys.GetValue(type, static key => new EnumCodec(key)) : null;

    private static readonly ConditionalWeakTable<Type, EnumCodec> EnumKeys = new();

    // Derive the identity from the declared key type. Never resolve a type from stored data.
    // 宣言されたキー型から識別子を作る。保存データから型をロードしない。
    private sealed class EnumCodec : CatalogKeyCodec
    {
        private readonly Type enumType;
        private readonly CatalogKeyCodec integer;
        internal override Type KeyType { get; }
        internal override string Id { get; }
        internal override int Version => 1;

        internal EnumCodec(Type type)
        {
            KeyType = type;
            enumType = Nullable.GetUnderlyingType(type) ?? type;
            integer = Standard(Enum.GetUnderlyingType(enumType))
                ?? throw new NotSupportedException("Unsupported enum storage type.");
            var identity = new StringBuilder();
            AppendType(identity, type);
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToString()));
            Id = $"enum-{integer.Id}-{Convert.ToHexStringLower(digest)}";
        }

        // FullName on a closed generic embeds assembly versions, including those of its arguments.
        // 閉じたジェネリック型の FullName には型引数のアセンブリの版も含まれる。
        private static void AppendType(StringBuilder id, Type type)
        {
            if (type.IsArray)
            {
                id.Append(type.IsSZArray ? "[]" : $"[{type.GetArrayRank().ToString(CultureInfo.InvariantCulture)}]");
                AppendType(id, type.GetElementType()!);
                return;
            }
            var definition = type.IsConstructedGenericType ? type.GetGenericTypeDefinition() : type;
            AppendName(definition.Assembly.GetName().Name!);
            AppendName(definition.FullName!);
            foreach (var argument in type.GenericTypeArguments) AppendType(id, argument);

            void AppendName(string name) => id.Append(name.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(name);
        }

        internal override StructureSelectionKey Encode(object key)
        {
            if (key.GetType() != enumType) throw new ArgumentException("Wrong enum key type.");
            var number = (IFormattable)Convert.ChangeType(key, integer.KeyType, CultureInfo.InvariantCulture);
            return new(Id, Version, number.ToString(null, CultureInfo.InvariantCulture));
        }

        internal override object Decode(StructureSelectionKey token)
        {
            Validate(token);
            var number = integer.Decode(new(integer.Id, integer.Version, token.Payload));
            return Enum.ToObject(enumType, number);
        }
    }

    internal static readonly CatalogKeyCodec Coordinate = new Typed<ResultArray<int>>(
        "array-coordinate", 1, EncodeCoordinate, DecodeCoordinate);

    private static string EncodeCoordinate(ResultArray<int> value)
        => string.Join(",", value.Select(i => i.ToString(CultureInfo.InvariantCulture)));

    private static ResultArray<int> DecodeCoordinate(string input)
    {
        // The CLR permits up to 32 axes, each with at most 11 signed decimal characters.
        if (input.Length > 32 * 12 - 1) throw new FormatException("Coordinate is too long.");
        var parts = input.Split(',');
        if (parts.Length is < 2 or > 32) throw new FormatException("Invalid coordinate dimension.");
        return new(System.Collections.Immutable.ImmutableArray.CreateRange(parts.Select(Integer<int>.Decode)));
    }

    private static readonly CatalogKeyCodec StringCodec=new Typed<string>("string",1,
        FieldSelectionSnapshot.RequireText, FieldSelectionSnapshot.RequireText);

    private static readonly CatalogKeyCodec GuidCodec=new Typed<Guid>("guid",1,
        x=>x.ToString("D"),x=>Guid.ParseExact(x,"D"));

    private static class Integer<T> where T:struct,IBinaryInteger<T>
    {
        private static string GetId()=>typeof(T)==typeof(byte)?"uint8":
            typeof(T)==typeof(sbyte)?"int8":typeof(T)==typeof(short)?"int16":
            typeof(T)==typeof(ushort)?"uint16":typeof(T)==typeof(int)?"int32":
            typeof(T)==typeof(uint)?"uint32":typeof(T)==typeof(long)?"int64":"uint64";
        internal static readonly CatalogKeyCodec Codec = new Typed<T>(GetId(), 1,
            x => x.ToString(null, CultureInfo.InvariantCulture), Decode);

        internal static T Decode(string input)
        {
            // Parse は末尾の NUL も許す。標準の整数キーは符号込みで最大 20 文字。
            Span<char> canonical = stackalloc char[20];
            if (input.Length > canonical.Length) throw new FormatException("Integer key is too long.");
            var value = T.Parse(input, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            if (!value.TryFormat(canonical, out int length, default, CultureInfo.InvariantCulture) ||
                !input.AsSpan().SequenceEqual(canonical[..length]))
                throw new FormatException("Noncanonical integer key.");
            return value;
        }
    }

    internal sealed class Typed<T>:CatalogKeyCodec where T:notnull
    {
        private readonly Func<T,string> encode;
        private readonly Func<string,T> decode;
        internal override Type KeyType=>typeof(T);
        internal override string Id {get;}
        internal override int Version {get;}

        internal Typed(string id,int version,Func<T,string> encode,Func<string,T> decode)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentOutOfRangeException.ThrowIfLessThan(version,1);
            ArgumentNullException.ThrowIfNull(encode);
            ArgumentNullException.ThrowIfNull(decode);
            Id=id;Version=version;this.encode=encode;this.decode=decode;
        }

        internal override StructureSelectionKey Encode(object key)
        {
            if(key is not T value)throw new ArgumentException("Wrong key type.");
            return new(Id,Version,encode(value)??throw new InvalidOperationException("Null key payload."));
        }

        internal override object Decode(StructureSelectionKey token)
        {
            Validate(token);
            var key=decode(token.Payload);
            if(key is null)throw new InvalidOperationException("Null decoded key.");
            return key;
        }
    }
}
