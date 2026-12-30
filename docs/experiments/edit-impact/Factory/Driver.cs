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

            // Keep equality / ownership probes and the direct, full calculation out of timed operations.
            CheckAgainstFull();
            var large = new Editor(Many());
            void Large(int minutes, decimal unitCost)
            {
                if (large.Held || large.Preview.Minutes != minutes ||
                    large.Preview.Output != 100m * minutes || large.Preview.UnitCost != unitCost)
                    throw new InvalidOperationException("Wrong calendar");
            }
            Measure.Case("factory-scaled-price", 32, () =>
            {
                large.Set(price, "40");
                Large(1184, 0.1m);
                large.Set(price, "30");
                Large(1184, 0.075m);
                return large.Preview.Minutes;
            });
            Measure.Case("factory-scaled-break", 32, () =>
            {
                large.Set(end, "2");
                Large(1183, 0.075m);
                large.Set(end, "1");
                Large(1184, 0.075m);
                return large.Preview.Minutes;
            });
        }

        // Maximum table sizes. Eight one-minute breaks per 45-minute shift.
        private static Draft Many() => Factory.Sample() with
        {
            Shifts = [.. Enumerable.Range(0, 32).Select(i => new ShiftRow(i + 1, i * 45, (i + 1) * 45))],
            Breaks = [.. Enumerable.Range(0, 256).Select(i =>
            {
                int start = i / 8 * 45 + (i % 8) * 4;
                return new BreakRow(i + 1, i / 8 + 1, start, start + 1);
            })]
        };

        private static void CheckAgainstFull()
        {
            var a = new Editor(Factory.Sample());
            var b = new Editor(Many());
            Cell price = new("", 0, "Price");
            Cell power = new("Machines", 1, "Power");
            Cell start = new("Shifts", 1, "Start");
            Cell end = new("Breaks", 1, "End");

            static bool Same(decimal? a, decimal? b) =>
                a.HasValue && b.HasValue ? decimal.GetBits(a.Value).SequenceEqual(decimal.GetBits(b.Value)) : a == b;

            static void Verify(Editor editor)
            {
                var expected = Factory.Calculate(editor.Valid);
                var current = editor.Preview;
                if (current.Minutes != expected.Minutes || !Same(current.UnitCost, expected.UnitCost)
                    || !Same(current.Output, expected.Output) || !Same(current.Energy, expected.Energy)
                    || !current.Steps.SequenceEqual(expected.Steps)
                    || !editor.Problems.SequenceEqual(Factory.Validate(editor.Working)))
                    throw new InvalidOperationException("Mismatch with full validation");
            }

            var original = a.Preview;
            ((StepResult[])original.Steps)[0] = new(-1, -1m, true);
            a.Set(price, "40.00");
            Verify(a);
            if (ReferenceEquals(original, a.Preview) || ReferenceEquals(original.Steps, a.Preview.Steps)
                || ReferenceEquals(original.Steps[1], a.Preview.Steps[1]))
                throw new InvalidOperationException("Exposed preview alias");
            b.Set(end, "2");
            Verify(b);
            a.Set(power, "3.5");
            Verify(a);
            b.Set(price, "42");
            Verify(b);
            a.Set(price, "-1");
            Verify(a);
            a.Set(start, "700");
            Verify(a);
            a.Set(price, "41.00");
            Verify(a);
            a.Set(end, "1100");
            Verify(a);
            a.Set(price, "39");
            Verify(a);
            if (!a.Undo() || !a.Redo()) throw new InvalidOperationException("History unavailable");
            Verify(a);
            a.Set(end, "780");
            Verify(a);
            a.Set(price, "40");
            Verify(a);
        }
    }
}
