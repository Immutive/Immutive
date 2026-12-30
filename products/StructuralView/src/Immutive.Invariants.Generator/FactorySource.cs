using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Immutive.Invariants.Generator;

internal sealed class FactorySource(INamedTypeSymbol type, IPropertySymbol[] properties, FactoryResources resources, bool generateRules, bool generatePartial)
{
    private const string Violation = "global::Immutive.Invariants.Violation";
    private const string Collections = "global::System.Collections.Generic";
    private const string Failures = Collections + ".IReadOnlyList<" + Violation + ">";
    private readonly string modelArguments = resources.Arguments();
    private readonly StringBuilder checks = new();
    private readonly StringBuilder descriptors = new();
    private readonly string cache = CacheName(type);
    private int descriptorCount;
    private string? singleCondition;
    private readonly string errors = UniqueName(properties, "errors");
    private readonly string result = UniqueName(properties, "result");
    private readonly string violations = UniqueName(properties, "violations");

    private readonly List<string>? rules = generateRules ? new() : null;

    private readonly StringBuilder? partialChecks = generatePartial ? new() : null;
    private readonly string missing = UniqueName(properties, "missing");
    private readonly Dictionary<string, string>? slots = generatePartial
        ? properties.Select((p, i) => (p.Name, Field: UniqueName(properties, "__slot" + i))).ToDictionary(p => p.Name, p => p.Field)
        : null;

    internal void AddPredicate(string guard, string call, string code, string[] members)
        => AddCheckCore(guard.Length == 0 ? $"!{call}" : $"{guard} && !{call}",
            rules == null ? null : guard.Length == 0 ? call : $"{guard} ? {call} : (bool?)null",
            code, "", members);

    internal void AddCheck(string condition, string code, string constraint, string member, (int Min, int Max)? range = null)
        => AddCheckCore(condition, rules == null ? null : $"!({condition})", code, constraint, new[] { member }, range);

    private void AddCheckCore(string condition, string? satisfied, string code, string constraint, string[] members, (int Min, int Max)? range = null)
    {
        string targets = string.Join(", ", members.Select(n => SymbolDisplay.FormatLiteral(n, true)));
        string metadata = range is { } bounds
            ? FormattableString.Invariant($" {{ DeclaredRange = ({bounds.Min}, {bounds.Max}) }}") : "";
        if (rules != null)
        {
            var input = UniqueName(properties, "input");
            var locals = string.Join(" ", members.Select(n => $"var @{n} = {input}.@{n};"));
            rules.Add($"new({SymbolDisplay.FormatLiteral(code, true)}, [{targets}], static {input} => {{ {locals} return {satisfied}; }}){metadata}");
        }
        checks.AppendLine($"        if ({condition})");
        string value = $"new {Violation}({SymbolDisplay.FormatLiteral(code, true)}, [{targets}]{modelArguments}{constraint}){metadata}";
        if (partialChecks != null)
        {
            var ready = string.Join(" && ", members.Select(n => $"this.{slots![n]}.Present"));
            var failure = resources.HasResources ? value : $"{cache}.Rule{descriptorCount}.Failure[0]";
            partialChecks.AppendLine($"            if ({ready} && ({condition}))");
            partialChecks.AppendLine($"                ({errors} ??= new()).Add({failure});");
        }
        if (resources.HasResources)
        {
            // Keep resource lookup and user-provided label access on the existing failure path.
            checks.AppendLine($"            ({errors} ??= new()).Add({value});");
            return;
        }

        // One descriptor per declaration, never per code (two ranges can have the same code).
        // Keep each initializer on its own type so one rejection need not initialize every rule.
        string field = "Rule" + descriptorCount++;
        singleCondition = descriptorCount == 1 ? condition : null;
        descriptors.AppendLine($"        internal static class {field}");
        descriptors.AppendLine("        {");
        descriptors.AppendLine($"            internal static readonly {Failures} Failure = [{value}];");
        descriptors.AppendLine("        }");
        checks.AppendLine($"            {errors}.Add({cache}.{field}.Failure);");
    }

    private static string CacheName(INamedTypeSymbol model)
    {
        string name = "__InvariantFailures";
        // A nested type can even hide a using alias inside the original declaration.
        var declaration = model.DeclaringSyntaxReferences[0].GetSyntax();
        while (declaration.DescendantTokens().Any(t => t.ValueText == name)) name += "_";
        return name;
    }

    internal string Build()
    {
        var name = "@" + type.Name;
        var fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var format = SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
            SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);
        string signature = string.Join(", ", properties.Select(p => $"{p.Type.ToDisplayString(format)} @{p.Name}"));
        string arguments = string.Join(", ", properties.Select(p => "@" + p.Name));
        // Nullable flow analysis cannot infer the null guards from the empty violation list.
        string validated = string.Join(", ", properties.Select(p => "@" + p.Name +
            (Factory.IsRequiredReference(p) ? "!" : "")));
        var source = new StringBuilder("// <auto-generated/>\n#nullable enable\n");
        if (!type.ContainingNamespace.IsGlobalNamespace)
            source.AppendLine($"namespace {type.ContainingNamespace.ToDisplayString()};");
        source.AppendLine($"partial {(type.IsRecord ? "record" : "class")} {name}");
        source.AppendLine("{");
        source.AppendLine($"    private {name}({signature})");
        source.AppendLine("    {");
        foreach (var property in properties)
            source.AppendLine($"        this.@{property.Name} = @{property.Name};");
        source.AppendLine("    }");
        source.AppendLine();
        source.AppendLine("    /// <summary>Creates a validated instance or throws an InvariantException.</summary>");
        source.AppendLine($"    public static {fullName} Create({signature})");
        source.AppendLine("    {");
        source.AppendLine($"        if ({fullName}.TryCreate({arguments}, out var {result}, out var {violations}))");
        source.AppendLine($"            return {result};");
        source.AppendLine($"        throw new global::Immutive.Invariants.InvariantException({violations});");
        source.AppendLine("    }");
        source.AppendLine();
        source.AppendLine("    /// <summary>Returns all violations without constructing an invalid instance.</summary>");
        source.AppendLine($"    public static bool TryCreate({signature},");
        source.AppendLine($"        [global::System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out {fullName}? {result},");
        source.AppendLine($"        out {Collections}.IReadOnlyList<{Violation}> {violations})");
        source.AppendLine("    {");
        bool capture = InputCapture.Enabled(type, properties);
        if (capture) InputCapture.WriteCall(source, type, properties, fullName, arguments);
        string failures = WriteChecks(source);
        source.AppendLine("        {");
        source.AppendLine($"            {result} = null;");
        source.AppendLine($"            {violations} = {failures};");
        source.AppendLine("            return false;");
        source.AppendLine("        }");
        source.AppendLine($"        {result} = new {fullName}({validated});");
        source.AppendLine($"        {violations} = global::System.Array.Empty<{Violation}>();");
        source.AppendLine("        return true;");
        source.AppendLine("    }");
        if (rules != null)
            WriteRules(source, fullName, validated, format);
        if (partialChecks != null)
            WritePartial(source, fullName, validated, format);
        if (!resources.HasResources)
        {
            source.AppendLine();
            // Keep the common two- and three-rule results local until every rule has run.
            // Only the descriptors are shared. Never cache a combination or an input.
            source.AppendLine($"    private {(singleCondition == null ? "struct" : "static class")} {cache}");
            source.AppendLine("    {");
            source.Append(descriptors);
            if (singleCondition == null) source.AppendLine($$"""
                        internal {{Failures}}? First;
                        internal {{Violation}}? Second;
                        private {{Violation}}? third;
                        private {{Collections}}.List<{{Violation}}>? many;

                        internal void Add({{Failures}} next)
                        {
                            if (First is null) First = next;
                            else Append(next[0]);
                        }

                        private void Append({{Violation}} next)
                        {
                            if (Second is null) Second = next;
                            else if (third is null) third = next;
                            else (many ??= new() { First![0], Second, third }).Add(next);
                        }

                        internal readonly {{Failures}} Multiple()
                        {
                            if (third is null) return [First![0], Second!];
                            return many is null ? [First![0], Second!, third] : many.AsReadOnly();
                        }
                """);
            source.AppendLine("    }");
        }
        source.AppendLine("}");
        if (capture) source.AppendLine(InputCapture.Recorder);
        return source.ToString();
    }

    private void WritePartial(StringBuilder source, string fullName, string validated, SymbolDisplayFormat format)
    {
        source.AppendLine("    /// <summary>Unchecked proposal. Omit an initializer to leave an argument unspecified.</summary>");
        source.AppendLine("    public readonly struct Partial");
        source.AppendLine("    {");
        foreach (var p in properties)
        {
            var inputType = p.Type.ToDisplayString(format) + (Factory.IsRequiredReference(p) ? "?" : "");
            var slot = slots![p.Name];
            source.AppendLine($"        private readonly (bool Present, {inputType} Value) {slot};");
            source.AppendLine("        /// <summary>Supply this argument, even when its value is null or default.</summary>");
            source.AppendLine($"        public {inputType} @{p.Name} {{ init => {slot} = (true, value); }}");
        }
        source.AppendLine("        /// <summary>Checks supplied arguments. Only a complete, valid proposal produces a model.</summary>");
        source.AppendLine($"        public ({fullName}? Model, {Failures} Violations, {Collections}.IReadOnlyList<string> Missing) Evaluate()");
        source.AppendLine("        {");
        source.AppendLine($"            {Collections}.List<string>? {missing} = null;");
        foreach (var p in properties)
        {
            var slot = slots![p.Name];
            source.AppendLine($"            var @{p.Name} = this.{slot}.Value;");
            source.AppendLine($"            if (!this.{slot}.Present) ({missing} ??= new()).Add({SymbolDisplay.FormatLiteral(p.Name, true)});");
        }
        source.AppendLine($"            if ({missing} is null)");
        source.AppendLine("            {");
        source.AppendLine($"                {fullName}.TryCreate({validated}, out var {result}, out var {violations});");
        source.AppendLine($"                return ({result}, {violations}, []);");
        source.AppendLine("            }");
        source.AppendLine($"            {Collections}.List<{Violation}>? {errors} = null;");
        source.Append(partialChecks);
        source.AppendLine($"            return (null, {errors} is null ? [] : {errors}.AsReadOnly(), {missing}.AsReadOnly());");
        source.AppendLine("        }");
        source.AppendLine("    }");
    }

    private void WriteRules(StringBuilder source, string fullName, string validated, SymbolDisplayFormat format)
    {
        source.AppendLine("    /// <summary>Unchecked arguments. Call Evaluate to run the complete factory.</summary>");
        source.AppendLine("    public readonly struct Input");
        source.AppendLine("    {");
        source.AppendLine("        /// <summary>Stores the proposed values without running any rules.</summary>");
        // An unchecked proposal (including default(Input)) can contain missing references.
        string InputType(IPropertySymbol p) => p.Type.ToDisplayString(format) + (Factory.IsRequiredReference(p) ? "?" : "");
        var signature = string.Join(", ", properties.Select(p => $"{InputType(p)} @{p.Name}"));
        source.AppendLine($"        public Input({signature})");
        source.AppendLine("        {");
        foreach (var p in properties)
            source.AppendLine($"            this.@{p.Name} = @{p.Name};");
        source.AppendLine("        }");
        foreach (var p in properties)
        {
            source.AppendLine("        /// <summary>Unchecked input value.</summary>");
            source.AppendLine($"        public {InputType(p)} @{p.Name} {{ get; }}");
        }
        source.AppendLine("        /// <summary>Runs TryCreate once and returns its model and ordered violations.</summary>");
        source.AppendLine($"        public ({fullName}? Model, {Failures} Violations) Evaluate()");
        source.AppendLine("        {");
        source.AppendLine($"            {fullName}.TryCreate({validated}, out var {result}, out var {violations});");
        source.AppendLine($"            return ({result}, {violations});");
        source.AppendLine("        }");
        // Isolate list initialization from user static fields on the partial model.
        string list = $"{Collections}.IReadOnlyList<global::Immutive.Invariants.InvariantRule<Input>>";
        source.AppendLine($"        internal static {list} Rules {{ get; }} =");
        source.AppendLine("        [");
        foreach (var rule in rules!)
            source.AppendLine($"            {rule},");
        source.AppendLine("        ];");
        source.AppendLine("    }");
        source.AppendLine("    /// <summary>Rule declarations in factory order. Inspecting them runs no rules.</summary>");
        source.AppendLine($"    public static {list} Rules => Input.Rules;");
    }

    // Emit the checks and the failure branch condition. Return the expression for
    // the complete, ordered result within that branch.
    private string WriteChecks(StringBuilder source)
    {
        if (singleCondition != null)
        {
            source.AppendLine($"        if ({singleCondition})");
            return $"{cache}.Rule0.Failure";
        }
        if (resources.HasResources)
        {
            source.AppendLine($"        {Collections}.List<{Violation}>? {errors} = null;");
            source.Append(checks);
            source.AppendLine($"        if ({errors} is not null)");
            return $"{errors}.AsReadOnly()";
        }
        source.AppendLine($"        {cache} {errors} = default;");
        source.Append(checks);
        source.AppendLine($"        if ({errors}.First is not null)");
        return $"{errors}.Second is null ? {errors}.First : {errors}.Multiple()";
    }

    private static string UniqueName(IEnumerable<IPropertySymbol> properties, string name)
    {
        while (properties.Any(p => p.Name == name))
            name += "_";
        return name;
    }
}
