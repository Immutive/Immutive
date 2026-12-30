
// Append to Generated.cs to run the standalone demo. No solver or Invariants package needed.
static class Example
{
    public static void Main(string[] args)
    {
        if (args.Length > 1 || !int.TryParse(args.Length == 0 ? "7" : args[0], out int demand)
            || demand is < 0 or > 8)
        {
            Console.Error.WriteLine("需要を 0〜8 の整数で指定してください。");
            Environment.ExitCode = 2;
            return;
        }

        Console.WriteLine($"40 個を箱詰め (5 個箱, 8 個箱)  {Generated.PackMin(40, 8, 5)} または {Generated.PackMax(40, 8, 5)}");

        // A supplier knows the demand. Only one bit can reach the kitchen before preparation.
        if (Generated.SupplyNeed(0, 8, 8, 3, 2) != 1 ||
            Generated.SupplyOptions(0, 8, 8, 3, 2) is not { } options ||
            Generated.SupplyQuestion(0, 8, 8, 3, 2, demand) is not int signal)
            throw new InvalidOperationException();
        int prepared = signal == 0 ? options.OptionA : options.OptionB;
        Console.WriteLine($"事前の回答は {signal}。選択肢 {options} のうち {prepared} 個を用意します。");
        int extra = Generated.SupplyResponse(0, 8, 8, 3, 2, signal, demand)
                    ?? throw new InvalidOperationException();
        Console.WriteLine($"確定した需要は {demand} 個。追加は {extra} 個、余りは {prepared + extra - demand} 個です。");

        foreach (int last in new[] { 0, 2 })
        {
            int[] plan = Generated.RampSequence(1, [(0, 2, 1), (0, 2, 0), (last, last, 0)])
                         ?? throw new InvalidOperationException();
            Console.WriteLine($"最後の指定が {last} なら、先頭から {string.Join(" → ", plan)}");
        }
    }
}
