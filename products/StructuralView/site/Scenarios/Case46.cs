// Input: Delivery option bits | 配送オプションのビット値
// Try: Try 1 for tracking or 3 for tracking plus cooling. The sign bit is always set. Inspect unnamed bits and restore the saved tracking selection. | 追跡は 1、追跡と冷蔵は 3 です。符号ビットは常に立てます。名前のないビットと、保存した追跡の指定を復元した結果を確認します。
using Immutive.StructuralView;

namespace Scenarios.Case46;

[Flags]
internal enum Service : sbyte
{
    Track = 1, Tracking = Track, Cool = 2, Both = Track | Cool, Signature = sbyte.MinValue
}
internal enum Zone { Remote = 3 }

[GenerateStructureSchema("delivery")]
internal sealed record Delivery(Zone Zone, Service Services);

public static class Example
{
    public static string Run(int input)
    {
        var delivery = new Delivery(Zone.Remote, (Service)input | Service.Signature);
        var schema = Delivery.StructureSchema;
        var fields = Delivery.StructureFields;
        var all = schema.Select(fields.Zone, fields.Services.All()).Read(delivery);

        // Aliases share a saved key. The composite value Both expands to two individual bits.
        // 別名も保存するキーは同じです。複合値 Both は個別の 2 ビットに分かれます。
        string Save(Service bit) => schema.Select(fields.Services.ByKey(bit)).SaveSelection();
        var saved = Save(Service.Track);
        if (saved != Save(Service.Tracking)) throw new InvalidOperationException("Alias mismatch.");
        var tracking = schema.RestoreSelection(saved).Read(delivery).Values.Single();
        var rows = all.Values.Select(v => $"{v.Path} = {v.Value}");
        return string.Join("\n", rows) + $"\nRestored Track   {tracking.Status}";
    }
}
