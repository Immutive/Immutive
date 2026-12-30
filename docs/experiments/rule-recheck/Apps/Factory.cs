using FactorySimulator;

namespace Trial
{
    internal static class Cases
    {
        internal static void Run()
        {
            // Use the real Editor. It builds the preview and validates outside ValidateWith.
            var editor = new Editor(Factory.Sample());
            Cell price = new("", 0, "Price");
            Cell start = new("Shifts", 1, "Start");
            Cell end = new("Breaks", 1, "End");

            void Expect(int minutes, decimal unitCost)
            {
                if (editor.Held || editor.Preview.Minutes != minutes || editor.Preview.Output != 100m * minutes ||
                    editor.Preview.UnitCost != unitCost)
                    throw new InvalidOperationException("Wrong production preview");
            }

            Measure.Case("factory-price", 256, () =>
            {
                editor.Set(price, "40");
                Expect(480, 0.1m);
                editor.Set(price, "30");
                Expect(480, 0.075m);
                return editor.Preview.Minutes;
            });
            Measure.Case("factory-break", 256, () =>
            {
                editor.Set(end, "790");
                Expect(470, 0.075m);
                editor.Set(end, "780");
                Expect(480, 0.075m);
                return editor.Working.Breaks[0].End;
            });
            Measure.Case("factory-pending", 128, () =>
            {
                editor.Set(start, "?");
                editor.Set(price, "40");
                if (!editor.Held || editor.Working.Price != 40m || editor.Valid.Price != 30m ||
                    editor.Preview.UnitCost != 0.075m ||
                    editor.Problems is not [{ Table: "Shifts", Id: 1, Field: "Start" }])
                    throw new InvalidOperationException("Lost held preview");
                editor.Set(start, "490");
                Expect(470, 0.1m);
                editor.Set(price, "30");
                editor.Set(start, "480");
                Expect(480, 0.075m);
                return editor.Working.Shifts[0].Start;
            });
            Measure.Case("factory-branch", 128, () =>
            {
                editor.Set(start, "-1");
                if (editor.Problems is not [{ Table: "Shifts", Id: 1, Field: "Start" }] ||
                    !editor.Undo() || !editor.CanRedo)
                    throw new InvalidOperationException("Expected rejection and undo");
                Expect(480, 0.075m);
                editor.Set(start, "490");
                Expect(470, 0.075m);
                if (editor.CanRedo) throw new InvalidOperationException("A stale branch survived");
                editor.Set(start, "480");
                Expect(480, 0.075m);
                return editor.Preview.Minutes;
            });
        }
    }
}
