// Input: Unit price | 単価
// Try: Change the price of two units. Both ways of selecting the new Subtotal field should give the same amount. | 単価を変えて、追加した小計を 2 通りの方法で選びます。どちらも 2 個分の金額になることを確認してください。
using Immutive.StructuralView;

namespace Scenarios.Case16;

[GenerateStructureSchema("lines")]
internal sealed record Line(int UnitPrice, int Quantity);

[GenerateStructureSchema("amounts")]
internal sealed class Amounts(Line line)
{
    public int Subtotal => line.UnitPrice * line.Quantity;
}

public static class Example
{
    public static string Run(int input)
    {
        var line = new Line(input, 2);
        var quote = Line.StructureSchema.Extend(Amounts.StructureSchema,
            item => new Amounts(item), out var added);

        // A field picker inspects the composed schema. Code can use the generated field directly.
        // 項目の選択画面では合成後の定義を調べます。コードでは生成した項目を直接指定できます。
        var field = quote.GetFields().Single(f => f.MemberId == nameof(Amounts.Subtotal));
        var picked = quote.Select(quote.GetSelection(field));
        var typed = quote.Select(added.Get(Amounts.StructureFields.Subtotal));

        var first = picked.Read(line).Values.Single();
        var second = typed.Read(line).Values.Single();
        if (!first.Path.Equals(second.Path) || !Equals(first.Value, second.Value) ||
            !Equals(first.Value, input * 2))
            throw new InvalidOperationException("The two selections should give the same subtotal.");

        return $"{field.MemberId} = {line.UnitPrice} × {line.Quantity}\n" +
            $"GetSelection → {first.Value}\nTyped field → {second.Value}";
    }
}
