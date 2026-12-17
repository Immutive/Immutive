namespace OrderExample;

internal static class ScreenExample
{
    internal static int Run(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("保存先または復元する設定ファイルを 1 つ指定してください。");
            return 1;
        }
        try
        {
            if (args[0] == "--save-screens")
                File.WriteAllText(args[1], SavedScreens.Save(new("area-weight", 1, 300, 550, 50)).ToJson());
            else
            {
                // Validate the tariff and schema before applying the saved selection to new inputs.
                // 料金表と定義を確認してから、新しい入力に保存済みの選択を適用する。
                var screens = SavedScreens.FromJson(File.ReadAllText(args[1])).Restore();
                var orders = screens.Orders.Compare(new(500, 100, 8), new(500, 100, 10));
                var parcels = screens.Parcels.Compare(new(false, 2), new(true, 3));
                foreach (var difference in orders.Changes.Concat(parcels.Changes))
                    Console.WriteLine($"{difference.Path}  {difference.Before?.Value} → {difference.After?.Value}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or
            System.Text.Json.JsonException or ArgumentException)
        {
            Console.Error.WriteLine(e is InvalidDataException ? e.Message :
                e is IOException or UnauthorizedAccessException ? "設定ファイルとアクセス権を確認してください。" :
                "保存した設定を復元できません。現在の画面で項目を選び直してください。");
            return 1;
        }
        return 0;
    }

    internal static void Check()
    {
        var rate = new Tariff("area-weight", 1, 300, 550, 50);
        var saved = SavedScreens.FromJson(SavedScreens.Save(rate).ToJson());
        var (orders, parcels) = saved.Restore();
        var totals = orders.Compare(new(500, 100, 8), new(500, 100, 10));
        if (!totals.After.Values.Select(v => v.Value).SequenceEqual([500, 10m]) ||
            totals.Changes.Single() is not { Before.Value: 8m, After.Value: 10m })
            throw new InvalidOperationException("税率を変えると税額だけが変わる想定です。");
        if (parcels.Compare(new(false, 2), new(true, 3)).Changes.Single() is not { Before.Value: 400L, After.Value: 700L })
            throw new InvalidOperationException("保存した料金表で送料を計算できません。");
        var high = SavedScreens.FromJson(SavedScreens.Save(rate with { PerKilogram = int.MaxValue }).ToJson());
        if (high.Restore().Parcels.Read(new(true, 3)).Values.Single().Value is not 6_442_451_491L)
            throw new InvalidOperationException("1 kg あたりの料金が大きいときも送料を 64 ビットで計算します。");

        foreach (var invalid in new[]
        {
            saved with { Version = 2 },
            saved with { Tariff = rate with { Rule = "unknown" } },
            saved with { Tariff = rate with { Version = 2 } },
            saved with { Tariff = rate with { Local = -1 } },
            saved with { Tariff = rate with { PerKilogram = 60 } }
        })
        {
            try { SavedScreens.FromJson(invalid.ToJson()).Restore(); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("未登録の規則や定義と一致しない料金を復元しました。");
        }
    }
}
