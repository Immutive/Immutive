using System.Globalization;
using FactorySimulator;

namespace Trial;

internal static class Workload
{
    internal static void Run()
    {
        var sample = Factory.Sample();
        Exercise(sample);
        string[] codes = ["A", "B", "C", "D"];
        Exercise(sample with
        {
            Products = [.. codes.Select((code, i) => new ProductRow(i + 1, code, code))],
            Machines = [.. Enumerable.Range(1, 1024).Select(i => new MachineRow(i, 1 + i % 2, "Mixer", 100m, 1m))],
            Rates = [.. Enumerable.Range(1, 4096).Select(i =>
                new RateRow(i, 1 + (i - 1) / 4, codes[(i - 1) % 4], i))]
        });
    }

    private static void Exercise(Draft input)
    {
        // Derive expected display values from the input before opening any editor.
        int count = input.Rates.Length;
        bool small = count == 2;
        var speeds = input.Rates.Select(r => r.Speed.ToString(CultureInfo.InvariantCulture)).ToArray();
        var last = new Cell("Rates", input.Rates[^1].Id, "Speed");
        int ReadLast(Editor editor)
        {
            var value = editor.Read(last);
            if (value != speeds[^1]) throw new InvalidOperationException("Unexpected last speed");
            return value.Length;
        }

        // Opening the application editor includes validation, reconstruction and simulation.
        Measure.Case($"factory-{count}-open-read-one", small ? 128 : 2, () => ReadLast(new Editor(input)));
        var editor = new Editor(input);
        Measure.Case($"factory-{count}-repeat-read-one", small ? 4096 : 256, () => ReadLast(editor));
        Measure.Case($"factory-{count}-read-all-pairs", small ? 1024 : 1, () =>
        {
            int length = 0;
            for (int i = 0; i < count; i++)
            {
                var row = input.Rates[i];
                var code = editor.Read(new("Rates", row.Id, "Product"));
                var speed = editor.Read(new("Rates", row.Id, "Speed"));
                if (code != row.Product || speed != speeds[i])
                    throw new InvalidOperationException($"Unexpected rate at index {i}");
                length += code.Length + speed.Length;
            }
            return length;
        });

        // Bound the work of the linear-scan implementation. Copy includes binding and TSV encoding.
        int selected = Math.Min(128, count);
        var indices = Enumerable.Range(0, selected).Select(i => count - 1 - i * (count - 1) / (selected - 1)).ToArray();
        var ids = indices.Select(i => input.Rates[i].Id).ToArray();
        string expected = string.Join("\n", indices.Select(i => input.Rates[i].Product + "\t" + speeds[i]));
        Measure.Case($"factory-{count}-copy-{selected}", small ? 512 : 4, () =>
        {
            string text = editor.Copy(ids, machines: false);
            if (text != expected) throw new InvalidOperationException("Unexpected rate selection or TSV");
            return text.Length;
        });
    }
}
