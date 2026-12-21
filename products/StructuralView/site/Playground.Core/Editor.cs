using System.Text.Json;
using System.Text.Json.Serialization;
using OrderExample;

namespace Playground.Core;

// A removed line never hands its ID to an unrelated line in the same snapshot.
// 削除した明細の ID を、同じ側の別の明細に使い回さない。
public sealed class LineIds
{
    private int nextBefore;
    private int nextAfter;

    public LineIds(Workshop model)
    {
        nextBefore = Next(model.Before);
        nextAfter = Next(model.After);
    }

    private static int Next(Order order) => order.Lines.Select(line => line.Id).DefaultIfEmpty().Max() + 1;

    public int Take(bool before) => before ? nextBefore++ : nextAfter++;
}

// Presets belong to this tab. Only concrete selections use the library interchange format.
// プリセットはタブ内で管理する。ライブラリの保存形式を使うのは項目を指定した場合のみ。
public sealed record Preset(int Id, string Name, Picker Settings)
{
    [JsonIgnore]
    public string? Selection { get; } = Settings is { CanSave: true }
        ? new Workshop { Picker = Settings }.Save() : null;

    public void Apply(Workshop model)
    {
        if (Selection is not null)
        {
            model.Restore(Selection);
            // A selection containing only shipping has no line selector in the library payload.
            // 送料だけを保存した場合、ライブラリの保存データに明細の指定は含まれない。
            model.Picker = model.Picker with { Scope = Settings.Scope, Key = Settings.Key, Minimum = Settings.Minimum };
        }
        else model.Picker = Settings;
    }
}

public sealed class Presets
{
    private readonly List<Preset> items = [];
    private int next = 1;

    public IReadOnlyList<Preset> Items => items;

    public Preset Add(string name, Picker settings)
    {
        if (!settings.IsValid) throw new ArgumentException("Choose at least one field.", nameof(settings));
        var entry = new Preset(next++, name.Trim(), settings);
        items.Add(entry);
        return entry;
    }

    public void Remove(Preset entry) => items.Remove(entry);

    // Store only the controls and optional name. Never persist the order itself.
    // 記録するのは選択条件と任意の名前だけで、注文の値は保存しない。
    public string Encode() => JsonSerializer.Serialize(
        items.Select(p => new StoredPicker(p.Id, p.Name, p.Settings)).ToArray(), TabJson.Default.StoredPickerArray);

    public static Presets Decode(string? json)
    {
        var result = new Presets();
        if (string.IsNullOrEmpty(json) || json.Length > 1_000_000) return result;
        try
        {
            var saved = JsonSerializer.Deserialize(json, TabJson.Default.StoredPickerArray);
            foreach (var entry in saved ?? [])
            {
                if (entry is { Id: > 0 and < int.MaxValue, Name.Length: <= 60, Settings: { IsValid: true, Key: >= 0 and <= 999999,
                    Minimum: >= 0m and <= 999999m } p } && Enum.IsDefined(p.Scope) && decimal.Round(p.Minimum, 2) == p.Minimum)
                {
                    if (entry.Id < result.next) continue;
                    result.next = entry.Id;
                    result.Add(entry.Name, p);
                }
            }
        }
        catch (JsonException) { return new(); }
        return result;
    }
}

internal sealed record StoredPicker(int Id, string Name, Picker Settings);

[JsonSourceGenerationOptions(IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(StoredPicker[]))]
internal sealed partial class TabJson : JsonSerializerContext;
