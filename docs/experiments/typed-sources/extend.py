"""Patch only the generator in a disposable application checkout, using its actual rule conditions."""
from pathlib import Path
import sys

root = Path(sys.argv[1])
if not (root / ".trial-253").is_file() or (root / ".git").exists():
    raise ValueError("Expected a trial stage")
factory = root / "products/StructuralView/src/Immutive.Invariants.Generator/FactorySource.cs"
original = factory.read_text()
text = original.replace("    private readonly StringBuilder checks", """    private readonly StringBuilder partialChecks = new();
    private readonly StringBuilder checks""")
site = '        string field = "Rule" + descriptorCount++;'
text = text.replace(site, site + '''
        string available = string.Join(" && ", members.Select(n => "__" + n + ".Value.HasValue"));
        partialChecks.AppendLine($"        if ({available} && ({condition}))");
        partialChecks.AppendLine($"            (failed ??= new()).Add({cache}.{field}.Failure[0]);");''')
end = '        source.AppendLine("}");\n        if (capture) source.AppendLine(InputCapture.Recorder);\n        return source.ToString();'
text = text.replace(end, r'''        if (resources.HasResources || properties.Any(p => p.Type.SpecialType != SpecialType.System_Int32))
            throw new System.NotSupportedException("The experiment only tests plain Int32 inputs.");
        string Inputs(System.Func<string, string> map) => string.Join(", ", properties.Select(p => map(p.Name)));
        string bound = $"global::Trial.Bound<{fullName}>";
        string pairs = Inputs(n => $"(nameof({fullName}.@{n}), __{n})");
        source.AppendLine($"    internal static {bound} __Inspect({Inputs(n => "global::Trial.Source __" + n)})");
        source.AppendLine("    {");
        foreach (var p in properties)
            source.AppendLine($"        int @{p.Name} = __{p.Name}.Value.GetValueOrDefault();");
        source.AppendLine($"        if ({string.Join(" && ", properties.Select(p => "__" + p.Name + ".Value.HasValue"))})");
        source.AppendLine("        {");
        source.AppendLine($"            if (TryCreate({arguments}, out var model, out var problems)) return new(model, problems, []);");
        source.AppendLine($"            return new(model, problems, [{pairs}]);");
        source.AppendLine("        }");
        source.AppendLine($"        {Collections}.List<{Violation}>? failed = null;");
        source.Append(partialChecks);
        source.AppendLine($"        return new(null, failed is null ? [] : failed, [{pairs}]);");
        source.AppendLine("    }");
        source.AppendLine("}");
        source.AppendLine("internal static partial class Bind");
        source.AppendLine("{");
        source.AppendLine($"    internal static {bound} {name}({Inputs(n => "global::Trial.Source @" + n)})");
        source.AppendLine($"        => {fullName}.__Inspect({arguments});");
''' + end)
if not all(text.count(x) == n for x,n in [("partialChecks",4), ("__Inspect",2)]):
    raise ValueError("Unrecognized generator revision")
factory.write_text(text)
