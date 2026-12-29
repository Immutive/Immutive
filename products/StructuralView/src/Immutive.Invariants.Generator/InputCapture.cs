using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Immutive.Invariants.Generator;

// Only an explicitly instrumented test build has a recorder. The generator never
// consults the environment or touches the file system during compilation.
internal static class InputCapture
{
    internal static bool Enabled(INamedTypeSymbol type, IPropertySymbol[] properties) =>
        type.DeclaringSyntaxReferences[0].SyntaxTree.Options.PreprocessorSymbolNames.Contains("IMMUTIVE_CAPTURE_INPUTS") &&
        properties.All(p => Tag(p.Type) != null);

    private static string? Tag(ITypeSymbol type)
    {
        bool optional = type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        if (optional) type = ((INamedTypeSymbol)type).TypeArguments[0];
        return type.SpecialType switch
        {
            SpecialType.System_Int32 => optional ? "int?" : "int",
            SpecialType.System_Boolean => optional ? "bool?" : "bool",
            _ => null
        };
    }

    internal static void WriteCall(StringBuilder source, INamedTypeSymbol type, IPropertySymbol[] properties,
                                   string fullName, string arguments)
    {
        string prefix = type.ContainingNamespace.IsGlobalNamespace
            ? "global::" : type.ContainingNamespace.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ".";
        string signature = string.Join(",", properties.Select(p => p.Name + ":" + Tag(p.Type)));
        source.AppendLine($"        if ({prefix}__ImmutiveTestInputs.Enabled)");
        source.AppendLine($"            {prefix}__ImmutiveTestInputs.Add(typeof({fullName}), \"{signature}\", {arguments});");
    }

    // File-local state gives each model its own deduplication and budget. Independent
    // test hosts never append to a shared file. Only bounded scalar values are serialized.
    internal const string Recorder = """
        file static class __ImmutiveTestInputs
        {
            private static readonly string? Directory = global::System.Environment.GetEnvironmentVariable("IMMUTIVE_INPUTS");
            private static readonly global::System.Collections.Generic.HashSet<string> Seen = new();
            private static global::System.IO.StreamWriter? Writer;
            private static volatile bool Limited;
            internal static bool Enabled => !Limited && !string.IsNullOrEmpty(Directory);

            internal static void Add(global::System.Type type, string signature, params object?[] values)
            {
                if (string.IsNullOrEmpty(Directory)) return;
                lock (Seen)
                {
                    if (Limited) return;
                    string row = global::System.Text.Json.JsonSerializer.Serialize(new object?[]
                        { type.Assembly.GetName().Name, type.FullName, signature, values });
                    if (!Seen.Add(row)) return;
                    if (Writer == null)
                    {
                        if (!global::System.IO.Path.IsPathFullyQualified(Directory))
                            throw new global::System.ArgumentException("Use an absolute IMMUTIVE_INPUTS directory.");
                        global::System.IO.Directory.CreateDirectory(Directory);
                        string file = global::System.IO.Path.Combine(Directory,
                            "immutive-" + global::System.Guid.NewGuid().ToString("N") + ".jsonl");
                        Writer = new global::System.IO.StreamWriter(new global::System.IO.FileStream(
                            file, global::System.IO.FileMode.CreateNew, global::System.IO.FileAccess.Write,
                            global::System.IO.FileShare.Read)) { AutoFlush = true };
                    }
                    Limited = Seen.Count > 4096;
                    Writer.WriteLine(Limited ? "null" : row);
                }
            }
        }
        """;
}
