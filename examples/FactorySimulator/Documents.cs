using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FactorySimulator;

public static partial class Documents
{
    public const int Limit = 2 * 1024 * 1024;
    private const int Depth = 8;
    private sealed record FileData(int Version, Draft Settings);

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = Depth)]
    [JsonSerializable(typeof(FileData))]
    private sealed partial class Wire : JsonSerializerContext;

    public static string Export(Draft valid)
    {
        var value = Factory.Build(valid).Edit();
        return JsonSerializer.Serialize(new FileData(1, value), Wire.Default.FileData);
    }

    public static Draft? Import(string text)
    {
        if (text is null || text.Length > Limit || Encoding.UTF8.GetByteCount(text) > Limit) return null;
        try
        {
            var file = JsonSerializer.Deserialize(text, Wire.Default.FileData);
            return file is { Version: 1, Settings: { } settings } && Factory.Validate(settings).Count == 0 ? settings : null;
        }
        catch (JsonException) { return null; }
    }
}
