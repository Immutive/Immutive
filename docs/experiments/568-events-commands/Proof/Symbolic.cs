using System.Diagnostics;
using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Immutive.Invariants;

namespace Proof;

// V is a mathematical integer or a Boolean. D says evaluation is defined in C#.
internal readonly record struct Term(string V, string D = "true")
{
    public static string Integer(int n) => n < 0 ? $"(- {-(long)n})" : n.ToString();

    public static Term Translate<T>(Expression<Func<Issued, Request, T>> expression)
    {
        Term Visit(Expression x)
        {
            if (x is ConstantExpression { Value: int n } && x.Type == typeof(int)) return new(Integer(n));
            if (x is MemberExpression { Member.Name: "Id", Type: var t } m && t == typeof(int))
            {
                if (m.Expression == expression.Parameters[0]) return new("s");
                if (m.Expression == expression.Parameters[1]) return new("e");
            }
            if (x is not BinaryExpression { Method: null, IsLifted: false } b)
                throw new NotSupportedException(x.NodeType.ToString());
            var left = Visit(b.Left);
            var right = Visit(b.Right);
            string both = $"(and {left.D} {right.D})";
            switch (x.NodeType)
            {
                case ExpressionType.AndAlso:
                    return new($"(and {left.V} {right.V})", $"(and {left.D} (=> {left.V} {right.D}))");
                case ExpressionType.LessThan: return new($"(< {left.V} {right.V})", both);
                case ExpressionType.Equal: return new($"(= {left.V} {right.V})", both);
                case ExpressionType.AddChecked:
                    string sum = $"(+ {left.V} {right.V})";
                    return new(sum, $"(and {both} (<= {Integer(int.MinValue)} {sum} {int.MaxValue}))");
                default: throw new NotSupportedException(x.NodeType.ToString());
            }
        }
        return Visit(expression.Body);
    }

    public static string Valid<T>(IEnumerable<InvariantRule<T>> rules, string value) where T : struct
    {
        // Never silently drop a method invariant, second range or unknown rule.
        if (rules.ToArray() is not [{ DeclaredRange: { } bounds, Members: ["Id"] }] || bounds.Minimum < 0)
            throw new NotSupportedException("Expected one nonnegative integer range on Id");
        return $"(<= {Integer(bounds.Minimum)} {value} {Integer(bounds.Maximum)})";
    }
}

internal readonly record struct Witness(int State, int Event);

internal static class Z3
{
    // Null means unsat only. Unknown and timeout cannot establish a property.
    internal static Witness? Find(string condition)
    {
        using var solver = Process.Start(new ProcessStartInfo("z3", "-in -smt2")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true
        }) ?? throw new InvalidOperationException("Z3 unavailable");
        var input = solver.StandardInput;
        input.WriteLine($"""
            (set-option :timeout 3000)
            (set-logic QF_LIA)
            (declare-const s Int)
            (declare-const e Int)
            (assert {condition})
            (check-sat)
            """);
        input.Flush();
        var result = solver.StandardOutput.ReadLine();
        if (result == "sat") input.WriteLine("(get-value (s e))");
        input.Close();
        string output = solver.StandardOutput.ReadToEnd();
        solver.WaitForExit();
        if (solver.ExitCode != 0) throw new InvalidOperationException($"Z3: {result} {output}");
        if (result == "unsat") return null;
        if (result == "unknown") throw new NotSupportedException("Z3 unknown");
        // All inputs in this experiment are nonnegative. Fail closed on unexpected output.
        var pair = Regex.Match(output, @"^\s*\(\(s (\d+)\)\s+\(e (\d+)\)\)\s*$");
        if (result != "sat" || !pair.Success) throw new InvalidOperationException($"Z3: {result} {output}");
        return new(int.Parse(pair.Groups[1].Value), int.Parse(pair.Groups[2].Value));
    }
}
