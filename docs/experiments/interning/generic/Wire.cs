using System.Runtime.Serialization;
using System.Text.Json;
using MessagePack;
using ProtoBuf;
using ProtoBuf.Meta;

namespace GenericProbe;

internal enum Format { Json, Protobuf, MessagePack }

// Transport objects are transient and never interned. A common, exact wire
// contract avoids losing scale or the sign of zero before testing equality.
[ProtoContract, DataContract]
internal sealed class Row
{
    [ProtoMember(1), DataMember(Order = 0)] public string? Label { get; set; }
    [ProtoMember(2), DataMember(Order = 1)] public string Code { get; set; } = "";
    [ProtoMember(3), DataMember(Order = 2)] public int Units { get; set; }
    [ProtoMember(4), DataMember(Order = 3)] public int Scale { get; set; }
    [ProtoMember(5), DataMember(Order = 4)] public long Bits { get; set; }

    public Row() { }
    internal Row(string? label, string code, int units, int scale, long bits) =>
        (Label, Code, Units, Scale, Bits) = (label, code, units, scale, bits);
    internal (string?,string,int,int,long) Fields => (Label, Code, Units, Scale, Bits);
}

[ProtoContract, DataContract]
internal sealed class Catalog
{
    [ProtoMember(1), DataMember(Order = 0)] public Row[] Rows { get; set; } = [];
}

[ProtoContract, DataContract]
internal sealed class Files
{
    [ProtoMember(1), DataMember(Order = 0)] public byte[][] Buffers { get; set; } = [];
}

internal static class Wire
{
    private static readonly RuntimeTypeModel Model = CreateModel();
    private static RuntimeTypeModel CreateModel()
    {
        var model = RuntimeTypeModel.Create();
        model.AutoCompile = false;
        model.Add(typeof(Row), true);
        model.Add(typeof(Catalog), true);
        model.Add(typeof(Files), true);
        return model;
    }

    internal static byte[] Encode(Format format, Row[] rows) => Pack(format, new Catalog { Rows = rows });

    internal static byte[] Pack<T>(Format format, T data) where T : class
    {
        if (format == Format.Json) return JsonSerializer.SerializeToUtf8Bytes(data);
        if (format == Format.MessagePack) return MessagePackSerializer.Serialize(data);
        using var stream = new MemoryStream();
        Model.Serialize(stream, data);
        return stream.ToArray();
    }

    internal static Row[] Decode(Format format, byte[] bytes) =>
        Unpack<Catalog>(format, bytes).Rows ?? throw new InvalidDataException("Missing rows");

    internal static T Unpack<T>(Format format, byte[] bytes) where T : class
    {
        try
        {
            var data = format switch
            {
                Format.Json => JsonSerializer.Deserialize<T>(bytes),
                Format.Protobuf => Model.Deserialize<T>(bytes.AsSpan()),
                Format.MessagePack => MessagePackSerializer.Deserialize<T>(bytes),
                _ => throw new ArgumentOutOfRangeException(nameof(format))
            };
            return data ?? throw new InvalidDataException("Missing catalog");
        }
        catch (Exception ex) when (ex is JsonException or ProtoException or EndOfStreamException
                                       or MessagePackSerializationException or OverflowException)
        {
            throw new InvalidDataException("Cannot decode catalog", ex);
        }
    }

    // Hand-encoded one-row fixtures, independent of the writers above.
    internal static byte[] Known(Format f) => f switch
    {
        Format.Json => """{"Rows":[{"Label":"A","Code":"USD","Units":10,"Scale":1,"Bits":0}]}"""u8.ToArray(),
        Format.Protobuf => Convert.FromHexString("0A0C0A01411203555344180A2001"),
        Format.MessagePack => Convert.FromHexString("919195A141A35553440A0100"),
        _ => throw new ArgumentOutOfRangeException(nameof(f))
    };
}
