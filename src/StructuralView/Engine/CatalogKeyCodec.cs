using System.Globalization;
using System.Numerics;

namespace Immutive.StructuralView.Engine;

/// <summary>キーを保存するためのデータです。照合には入力のキー比較規則を使います。</summary>
/// <param name="CodecId">キーの符号化方式の識別子。</param>
/// <param name="Version">この方式の版。</param>
/// <param name="Payload">表示言語に依存しない値の表現。</param>
internal sealed record CatalogKeyToken(string CodecId, int Version, string Payload);

internal abstract class CatalogKeyCodec
{
    internal abstract Type KeyType { get; }
    internal abstract string Id { get; }
    internal abstract int Version { get; }

    internal void Validate(CatalogKeyToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if(!StringComparer.Ordinal.Equals(Id,token.CodecId)||Version!=token.Version)
            throw new NotSupportedException("Unknown or incompatible key codec.");
        ArgumentNullException.ThrowIfNull(token.Payload);
    }

    internal abstract CatalogKeyToken Encode(object key);
    internal abstract object Decode(CatalogKeyToken token);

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
           type==typeof(ulong)?Integer<ulong>.Codec:null;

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
        var result = new ResultArray<int>(System.Collections.Immutable.ImmutableArray.CreateRange(
            parts.Select(p => int.Parse(p, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture))));
        return EncodeCoordinate(result) == input ? result : throw new FormatException("Noncanonical coordinate.");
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
        internal static readonly CatalogKeyCodec Codec=new Typed<T>(GetId(),1,
            x=>x.ToString(null,CultureInfo.InvariantCulture),
            x=>T.Parse(x,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture));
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

        internal override CatalogKeyToken Encode(object key)
        {
            if(key is not T value)throw new ArgumentException("Wrong key type.");
            return new(Id,Version,encode(value)??throw new InvalidOperationException("Null key payload."));
        }

        internal override object Decode(CatalogKeyToken token)
        {
            Validate(token);
            var key=decode(token.Payload);
            if(key is null)throw new InvalidOperationException("Null decoded key.");
            return key;
        }
    }
}
