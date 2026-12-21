namespace Immutive.StructuralView.Inputs;

// Keep typed values and unconverted input only while the field stays visible.
// 表示を継続している項目だけ、型付きの値と変換前の入力を保持する。
internal sealed class DetailBaseline
{
    private readonly Dictionary<string, object> values = new();
    private string? address;

    internal void Clear()
    {
        address = null;
        values.Clear();
    }

    internal int Count(string group, IEnumerable<(string Address, object? State)> fields)
    {
        if (address != group) Clear();
        address = group;
        int count = 0;
        var visible = new HashSet<string>();
        foreach (var (key, state) in fields)
        {
            if (state == null) continue;
            visible.Add(key);
            if (!values.TryAdd(key, state) && !Equals(values[key], state)) count++;
        }
        foreach (var key in values.Keys.Where(k => !visible.Contains(k)).ToArray()) values.Remove(key);
        return count;
    }
}
