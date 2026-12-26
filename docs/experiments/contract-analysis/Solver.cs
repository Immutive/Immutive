using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

// Small Linux-only bridge to the installed Z3 library. All commands are fixed by this experiment.
internal sealed class Solver : IDisposable
{
    private const string Lib = "libz3.so.4";
    [DllImport(Lib)] private static extern nint Z3_mk_config();
    [DllImport(Lib)] private static extern void Z3_del_config(nint config);
    [DllImport(Lib)] private static extern nint Z3_mk_context(nint config);
    [DllImport(Lib)] private static extern void Z3_del_context(nint context);
    [DllImport(Lib)] private static extern nint Z3_get_full_version();
    [DllImport(Lib)] private static extern nint Z3_eval_smtlib2_string(nint context, string commands);

    private readonly nint context;
    public void Dispose() => Z3_del_context(context);

    internal Solver()
    {
        Console.WriteLine($"Z3 {Marshal.PtrToStringUTF8(Z3_get_full_version())}");
        var config = Z3_mk_config();
        try { context = Z3_mk_context(config); }
        finally { Z3_del_config(config); }
    }

    internal string Run(string commands)
    {
        string answer = Marshal.PtrToStringUTF8(Z3_eval_smtlib2_string(context, commands))!.Trim();
        if (answer.StartsWith("(error", StringComparison.Ordinal)) throw new InvalidOperationException(answer);
        return answer;
    }

    internal Input? Witness(string condition)
    {
        var point = Point(condition, "m", "c", "a");
        return point is { } p ? new(p.First, p.Second, p.Third) : null;
    }

    internal bool Satisfiable(string answer) => answer switch
    {
        "sat" => true,
        "unsat" => false,
        "unknown" => throw new InvalidOperationException("UNKNOWN " + Run("(get-info :reason-unknown)")),
        _ => throw new InvalidOperationException(answer)
    };

    internal (int First, int Second, int Third)? Point(string condition, string first, string second, string third)
    {
        var values = Values(condition, first, second, third);
        return values == null ? null : (values[0], values[1], values[2]);
    }

    internal int[]? Values(string condition, params string[] names)
    {
        string answer = Run($"(push) (assert {condition}) (check-sat)");
        try
        {
            if (!Satisfiable(answer)) return null;
            string values = Run($"(get-value ({string.Join(' ', names)}))");
            static int Read(string values, string name)
            {
                var match = Regex.Match(values, $@"\({name}\s+(\(-\s+)?(\d+)\)");
                if (!match.Success) throw new FormatException(values);
                long magnitude = long.Parse(match.Groups[2].Value);
                return checked((int)(match.Groups[1].Success ? -magnitude : magnitude));
            }
            return names.Select(name => Read(values, name)).ToArray();
        }
        finally { Run("(pop)"); }
    }
}
