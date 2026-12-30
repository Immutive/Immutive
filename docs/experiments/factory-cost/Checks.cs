using FactorySimulator;

internal static class Checks
{
    static readonly Cell Unused = new("Rates", 2, "Speed"), Used = new("Rates", 1, "Speed"),
        Product = new("Lines", 1, "Product"), End = new("Shifts", 1, "End");

    internal static void Check(Func<Draft, Trial> create)
    {
        var original = Workload.Create(2, 2);
        var left = create(original);
        var right = create(original);
        left.Set(Unused, "75");
        right.Set(Unused, "90");
        // Same source, edit key, ordinal and visible result, different latent speed.
        Expect(left.View.Revision == right.View.Revision && left.View.Preview.Output == 48_000 &&
               right.View.Preview.Output == 48_000);
        left.Set(Product, "P2");
        right.Set(Product, "P2");
        Expect(left.View.Preview.Output == 36_000 && right.View.Preview.Output == 43_200);
        right.Other(e => Expect(e.Undo()));
        right.Set(Unused, "95");
        Expect(!right.View.CanRedo);
        right.Set(Product, "P2");
        Expect(right.View.Preview.Output == 45_600 && left.View.Preview.Output == 36_000);

        var reference = new Trial(original, Mode.Plain);
        var trial = create(original);
        void Advance(Action<Trial> operation)
        {
            operation(reference);
            operation(trial);
            CheckCases.Equal(reference.View, trial.View);
        }
        Advance(t => t.Set(Used, "0"));
        Advance(t => t.Set(End, "470"));
        Expect(trial.View.Problems[0].Table == "Rates");
        Advance(t => t.Set(Used, "112"));
        Expect(trial.View.Problems[0].Table == "Shifts" && trial.View.Preview.Output == 48_000);
        Advance(t => t.Set(End, "1080"));
        Expect(!trial.View.Held && trial.View.Preview.Output == 59_400);
        Advance(t => t.Other(e => Expect(e.Paste([1, 3], false, "A\t86\nA\t75", e.Revision))));
        Expect(trial.View.Preview.Output == 40_500);
        Advance(t => t.Other(e => Expect(!e.Paste([1, 3], false, "A\t55\nA\t0", e.Revision))));
        Advance(t => t.Other(e => Expect(e.Undo())));
        Advance(t => t.Other(e => Expect(e.Redo())));
        Advance(t => t.Other(e => e.Cancel()));
        Expect(trial.View.Preview.Output == 48_000 && !trial.View.Dirty);
        // Failure inside the synchronous dispatch scope must not poison the next valid edit.
        Advance(t =>
        {
            try
            {
                t.Other(e => Factory.Calculate(e.Working with { Price = -1 }));
                throw new Exception("Expected invalid factory");
            }
            catch (ArgumentException ex) when (ex.ParamName == "draft") { }
        });
        Advance(t => t.Set(End, "1080"));
        Expect(trial.View.Preview.Output == 54_000);

        static void Expect(bool condition)
        {
            if (!condition) throw new InvalidOperationException("Independent expectation failed");
        }
    }
}
