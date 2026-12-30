using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Immutive.Invariants.Generator;

// Experiment in the original generator. The formula and argument lists come
// from the same semantic binding that already emits TryCreate.
internal sealed partial class Trial(INamedTypeSymbol model, IPropertySymbol[] inputs, bool immutable)
{
    private const string Runtime = "global::Immutive.Invariants.Window";
    private readonly List<(string Expression, string Code, string[] Fields, bool Safe)> rules = new();
    private readonly string[] names = inputs.Select(p => p.Name).ToArray();
    private readonly string[] symbols = model.DeclaringSyntaxReferences[0].SyntaxTree.Options.PreprocessorSymbolNames.ToArray();
    internal bool NextSafe = true;
    internal void Capture(string condition, string code, string[] members)
    {
        rules.Add((condition, code, members, NextSafe));
    }

    internal bool Enabled => (!Selective || chosen >= 0) && immutable && names.Length == 3 &&
        inputs.All(p => p.Type.SpecialType == SpecialType.System_Int32 && !p.Name.StartsWith("__trial", System.StringComparison.Ordinal)) &&
        rules.Count is >= 2 and <= 30 && rules.Any(r => r.Safe) &&
        !InputCapture.Enabled(model, inputs);

    internal void Explain(StringBuilder s)
    {
        s.AppendLine($"// proof immutable={immutable} eligible={Enabled} rules={rules.Count}");
        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            s.AppendLine($"// proof {i} safe={rule.Safe} inputs={string.Join(",",rule.Fields)}");
        }
    }

    internal void Storage(StringBuilder s)
    {
        if (Enabled && Selective)
        {
            string names = string.Join(", ", rules[chosen].Fields.Select((_, i) => "V" + i));
            s.AppendLine($"        internal struct Entry {{ internal int {names}, Wait, Misses; internal bool Rejected, Valid; }}");
            s.AppendLine("        [global::System.ThreadStatic] internal static Entry Last;");
        }
        else if (Enabled)
        {
            s.AppendLine("        internal readonly record struct Entry(int A, int B, int C, int Failed, bool Valid);");
            s.AppendLine("        [global::System.ThreadStatic] internal static Entry Last;");
        }
    }

    internal void Emit(StringBuilder s, string cache, string errors)
    {
        if (Selective) { Select(s, cache, errors); return; }
        bool trace = symbols.Contains("TRIAL_TRACE");
        string outside = trace ? Runtime + ".Audit.Mode == \"exact\"" : symbols.Contains("TRIAL_SESSION") ? "false" : "true";
        s.AppendLine($"        ref var __trialSlot = ref {Runtime}.Fetch(ref {cache}.Last, {outside}, out bool __trialEnabled);");
        if (trace) s.AppendLine($"        if ({Runtime}.Audit.Mode == \"full\") __trialEnabled = false;");
        s.AppendLine("        var __trialOld = __trialSlot;");
        s.AppendLine($"        int __trialDelta = __trialEnabled && __trialOld.Valid ?");
        s.AppendLine($"            ((@{names[0]} == __trialOld.A ? 0 : 1) | (@{names[1]} == __trialOld.B ? 0 : 2) | (@{names[2]} == __trialOld.C ? 0 : 4)) : 7;");
        s.AppendLine("        int __trialFailed = 0;");
        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            int mask = 0;
            for (int k = 0; k < names.Length; k++)
                if (rule.Fields.Contains(names[k])) mask |= 1 << k;
            bool safe = rule.Safe && mask != 0 && rule.Fields.All(names.Contains);
            string skip = safe ? $"(__trialDelta & {mask}) == 0" : "false";
            string fail = safe ? $"{skip} ? (__trialOld.Failed & {1 << i}) != 0 : ({rule.Expression})" : rule.Expression;
            s.AppendLine($"        bool __trialFailure{i} = {fail};");
            if (trace)
            {
                var key = SymbolDisplay.FormatLiteral($"{model.Name}.{i}", true);
                s.AppendLine($"        {Runtime}.Audit.Visit({key}, {skip}, __trialFailure{i});");
            }
            s.AppendLine($"        if (__trialFailure{i})");
            s.AppendLine("        {");
            if (safe) s.AppendLine($"            __trialFailed |= {1 << i};");
            s.AppendLine($"            {errors}.Add({cache}.Rule{i}.Failure);");
            s.AppendLine("        }");
        }
        s.AppendLine($"        if (__trialEnabled) __trialSlot = new(@{names[0]}, @{names[1]}, @{names[2]}, __trialFailed, true);");
    }
}
