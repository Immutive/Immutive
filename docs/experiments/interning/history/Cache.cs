using ConfigurationEditor;
using Interning;
using Selective;

namespace HistoryStudy;

internal enum Mode
{
    Off, Last2, Last8, Last20, Last21, Last22, Epoch21, Session, Weak, Graph, Fresh, Fresh20
}

// Settings is sealed. Its accepted values use a single comparer and ordered rows;
// for this schema only, default equality agrees with all observable construction state.
internal sealed class Cache(Mode mode)
{
    private readonly Settings?[]? recent = mode switch
    {
        Mode.Last2 => new Settings[2],
        Mode.Last8 => new Settings[8],
        Mode.Last20 or Mode.Fresh20 => new Settings[20],
        Mode.Last21 => new Settings[21],
        Mode.Last22 => new Settings[22],
        _ => null
    };
    private readonly InterningContext? weak = mode == Mode.Weak ? InterningContext.CreateWeak() : null;
    private HashSet<Settings>? pool;
    private AdmissionWindow? hints;
    private int saves;
    internal int Entries => weak?.Inspect<Settings>().Entries
        ?? (recent != null ? recent.Count(x => x != null) : pool?.Count ?? 0);

    private readonly struct Key(Settings value) : IKey<Settings>
    {
        public int Hash => value.GetHashCode();
        public bool Matches(Settings candidate) => value.Equals(candidate);
        public Settings Build() => value;
    }

    // Lower estimate for a *fresh JSON import* on this measured x64 runtime.
    // Each row and its newly decoded name are separate. Omit all containers.
    // Graph intentionally misattributes the same bytes to edits as a control.
    internal static int RowBytes(Settings value)
    {
        int size = 0;
        foreach (var row in value.Queues) size += 32 + ((22 + 2 * row.Name.Length + 7) & ~7);
        return size;
    }

    internal Settings Resolve(Settings value, bool imported, out bool found)
    {
        found = false;
        if (mode is Mode.Graph or Mode.Fresh or Mode.Fresh20)
        {
            int bytes = mode == Mode.Graph || imported ? RowBytes(value) : 0;
            if (bytes < 4096)
            {
                if (recent != null) recent[saves++ % recent.Length] = null;
                return value;
            }
            if (mode != Mode.Fresh20 && !(hints ??= new()).Accept(bytes, value.GetHashCode())) return value;
        }
        if (recent != null)
        {
            // FIFO of successful publications, not distinct keys or UI actions.
            Settings winner = value;
            foreach (var item in recent)
                if (value.Equals(item))
                {
                    found = true;
                    winner = item!;
                    break;
                }
            recent[saves++ % recent.Length] = winner;
            return winner;
        }
        if (weak != null)
        {
            var winner = weak.GetOrAdd<Settings, Key>(new(value));
            found = !ReferenceEquals(winner, value);
            return winner;
        }
        if (mode == Mode.Epoch21 && saves++ % 21 == 0) pool = null;
        pool ??= new();
        if (pool.TryGetValue(value, out var hit))
        {
            found = true;
            return hit;
        }
        pool.Add(value);
        return value;
    }
}
