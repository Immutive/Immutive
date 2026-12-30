"""Import only the implementations into a fresh, disposable generator project."""
from pathlib import Path
import shutil
import sys

here = Path(__file__).resolve().parent
stage = Path(sys.argv[1]).resolve()
products = stage / "products"
target = (products / "StructuralView/src/Immutive.Invariants.Generator").resolve()
if ((stage / ".git").exists() or stage in here.parents or stage not in target.parents or
        not (target / "Immutive.Invariants.Generator.csproj").is_file()):
    raise ValueError("Expected a disposable copy, not a checkout")

# Both analyzers normally publish findings via the driver. The spike consumes
# positive evidence instead, independently of suppression settings and analyzer order.
def import_checks(path):
    source = path.read_text(encoding="utf-8-sig")
    name = path.stem
    if name.endswith("Analyzer"):
        marker = f"[DiagnosticAnalyzer(LanguageNames.CSharp)]\npublic sealed class {name} : DiagnosticAnalyzer"
        if source.count(marker) != 1:
            raise ValueError(f"Unexpected analyzer header in {path}")
        source = source.replace(marker, f"internal sealed class {name}").replace("public override ", "public ")
        # Existing diagnostics already have their own product's release ledger.
        source = "#pragma warning disable RS2008\n" + source
    if name == "ImmutabilityAnalyzer":
        source = source.replace("    private sealed class Rules\n", """
    internal static bool Verify(Compilation compilation, INamedTypeSymbol type, CancellationToken token) =>
        compilation.Assembly.GetTypeByMetadataName("Immutive.Immutability.ImmutableAttribute") is { } marker &&
        new Rules(compilation, marker).Verified(type, token);

    private sealed class Rules
""")
        source = source.replace("        public void Analyze(SymbolAnalysisContext context)", """
        internal bool Verified(INamedTypeSymbol type, CancellationToken token)
        {
            var (attribute, mutable) = Markers(type);
            var walk = new Traversal(type);
            return attribute is not null && !mutable &&
                InspectMembers(type, 0, ref walk, token).Severity == State.Verified;
        }

        public void Analyze(SymbolAnalysisContext context)""")
    return source

destination = target / "RuleProof"
destination.mkdir()
shutil.copyfile(here / "Proof.cs", destination / "Proof.cs")
roots = products if (products / "Purity/src/Immutive.Purity/Inspection.cs").is_file() else here.parents[3] / "products"
sources = [roots / "Immutability/src/Immutive.Immutability/ImmutabilityAnalyzer.cs"]
sources.extend(p for p in (roots / "Purity/src/Immutive.Purity").glob("*.cs") if p.name != "MarkerGenerator.cs")
for path in sources:
    (destination / path.name).write_text(import_checks(path), encoding="utf-8")
