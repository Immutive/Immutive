using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Diagnostics.CodeAnalysis;

// Collect additional obligations only for the census. This does not opt in
// additional methods or change the primary diagnostic or its severity.
internal sealed class ExplainOptions : AnalyzerConfigOptionsProvider
{
    private sealed class Settings(bool enabled) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            value = enabled && key == "immutive_purity_include_blockers" ? "true" : null;
            return value != null;
        }
    }

    public override AnalyzerConfigOptions GlobalOptions { get; } = new Settings(true);
    private readonly Settings empty = new(false);
    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => empty;
    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => empty;
}
