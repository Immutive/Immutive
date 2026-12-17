using System.Globalization;
using Scenarios;

if (args is [var number, var value] && int.TryParse(number, out int id) && id >= 1 && id <= Samples.Count &&
    int.TryParse(value, out int input) && input is >= 1 and <= 99)
{
    Console.WriteLine(Samples.Run(id, input));
    return 0;
}
if (args is not ["--check"])
{
    Console.Error.WriteLine($"Usage: RunExamples <1..{Samples.Count}> <1..99>");
    return 1;
}

// The same input should give the same answer after a different example or value.
// 別の値や例を実行した後も、元の入力なら同じ答えになることを確かめる。
foreach (string culture in new[] { "en-US", "ja-JP" })
{
    CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
    for (int n = 1; n <= Samples.Count; n++)
    {
        string Run(int x)
        {
            try { return Samples.Run(n, x); }
            catch (Exception ex) { throw new InvalidOperationException($"Example {n:D2}({x})", ex); }
        }

        var first = Run(7);
        bool responds = false;
        for (int x = 1; x <= 99; x++)
        {
            var answer = Run(x);
            if (string.IsNullOrWhiteSpace(answer))
                throw new InvalidOperationException($"Empty result from example {n:D2}({x}).");
            CheckResult(n, x, answer);
            responds |= first != answer;
        }
        if (!responds || first != Run(7))
            throw new InvalidOperationException($"Check input and repeatability for example {n:D2}.");
    }
    Console.WriteLine($"{culture} · {Samples.Count} examples passed.");
}
return 0;

// Check visible outcomes independently of the implementation displayed in the browser.
// ブラウザーに掲載する実装から独立して、利用者に見える結果を照合する。
static void CheckResult(int id, int input, string result)
{
    bool valid = id switch
    {
        32 => result.Contains($"Shipping fee   1,200.00 → 1,2{input:00}.00") &&
              result.Contains($"送料   1.200,00 → 1.2{input:00},00"),
        33 => result.Contains($"Zone{input}_Fee") && result.EndsWith("Cost = 1200", StringComparison.Ordinal),
        36 => result.Split("After order") is [var before, var after] &&
              before.IndexOf("10 → 11", StringComparison.Ordinal) < before.IndexOf("20 → 21", StringComparison.Ordinal) &&
              after.IndexOf("20 → 21", StringComparison.Ordinal) < after.IndexOf("10 → 11", StringComparison.Ordinal) &&
              !before.Contains("3 / Quantity") && after.Contains("3 / Quantity"),
        37 => result.Contains("Quote Estimate → Invoice Final price") &&
              result.Contains($"| {input} | {input} | Modified (Same rounded price)"),
        38 => result.Split('\n') is ["All", var values, var changes, "First only", var value, var change] &&
              values == $"Values   $.Quantities[0] = {input}, $.Quantities[1] = 4, $.Quantities[2] = 8" &&
              changes == $"Changes  $.Quantities[0] 0 → {input}, $.Quantities[2] 6 → 8" &&
              value == $"Values   $.Quantities[0] = {input}" && change == $"Changes  $.Quantities[0] 0 → {input}",
        40 => result.Split('\n').Length == 3 && result.Contains("Billing   Kyoto → Kyoto") &&
              result.Contains($"$.Lines[7].Price   100 → {input}") && result.Contains("$.Shipping.City   Kyoto → Nara"),
        41 => result == $"Definition   Shipments / [] / Quantities / []\nInput   $.Shipments[7].Quantities[1] = {input}",
        43 => result == $"{input}, 100, 101 → 101, 100, {input}   Reordered (Visible)\n" +
                        $"{input}, 101 → 101, {input}   Reordered (PartiallyVisible)\n" +
                        $"{input} → {input}   Reordered (Hidden)",
        45 when CultureInfo.CurrentUICulture.Name == "en-US" =>
            result.Contains($"*Not projected* → {input} (Modified)") && result.Contains("*Hidden*") &&
            result.Contains("*Missing*") && result.Contains("*Null*") && result.Contains("*Empty string*"),
        _ => true
    };
    if (!valid) throw new InvalidOperationException($"Example {id:D2}({input}) displayed an unexpected result.\n{result}");
}
