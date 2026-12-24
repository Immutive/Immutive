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
        string answer = Run($"(push) (assert {condition}) (check-sat)");
        try
        {
            if (answer == "unsat") return null;
            if (answer == "unknown")
                throw new InvalidOperationException("UNKNOWN " + Run("(get-info :reason-unknown)"));
            if (answer != "sat") throw new InvalidOperationException(answer);
            string values = Run("(get-value (m c a))");
            static int Read(string values, string name)
            {
                var match = Regex.Match(values, $@"\({name}\s+(\(-\s+)?(\d+)\)");
                if (!match.Success) throw new FormatException(values);
                long magnitude = long.Parse(match.Groups[2].Value);
                return checked((int)(match.Groups[1].Success ? -magnitude : magnitude));
            }
            return new(Read(values, "m"), Read(values, "c"), Read(values, "a"));
        }
        finally { Run("(pop)"); }
    }
}
