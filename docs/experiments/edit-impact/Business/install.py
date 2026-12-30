"""Bridge the successful preview suffix in a scratch copy. No save/commit path is eligible."""
from pathlib import Path
import sys

root, mode = Path(sys.argv[1]).resolve(), sys.argv[2]
if not (root / ".trial-536").is_file() or (root / ".git").exists() or mode not in ("narrow", "wide"):
    raise ValueError("Expected an experimental copy and narrow or wide mode")
app = root / "examples/BusinessDataManagement"
view, ledger = app / "Workspace.razor", app / "Ledger.cs"
if any(root not in file.resolve().parents or file.is_symlink() for file in (view, ledger)):
    raise ValueError("Indirect sources unsupported")


def replace(text, old, new):
    if text.count(old) != 1:
        raise ValueError("Review preview adapter for " + old)
    return text.replace(old, new)


# A successful preview creates one fresh Allocation per distinct, known group.
# Count real factory calls on misses, even for invalid rows, without guessing from row count.
model = ledger.read_text()
site = '                    if (Allocation.TryCreate('
model = replace(model, '    internal sealed class LineTotals\n    {',
                '''    internal sealed class LineTotals
    {
#if IMPACT_TRACE
        internal int TrialAttempts;
#endif''')
model = replace(model, site, '''#if IMPACT_TRACE
                    if (reserve == null)
                    {
                        TrialAttempts++;
                        global::Probe.Impact.Count("business.called");
                    }
#endif
''' + site)

source = view.read_text()
source = replace(source, '        edit.ValidateWith(Validate);',
                 '''        var prior = new SuccessfulLines(edit);
        edit.ValidateWith(f => Validate(f, prior));''')
signature = '    private IEnumerable<EditProblem> Validate(DraftStructureEditing.Fields0 f)'
source = replace(source, signature, '''    // A registration owns just its last successful suffix. The workspace may open another order.
    private sealed class SuccessfulLines(DraftEditSession session)
    {
        internal readonly DraftEditSession Session = session;
        internal ImpactPoint Point;
        internal WeakReference<Book>? Snapshot;
        internal WeakReference<Catalog>? Products;
        internal long Order;
#if IMPACT_TRACE
        internal int Attempts, Rows;
#endif
    }

    private IEnumerable<EditProblem> Validate(DraftStructureEditing.Fields0 f, SuccessfulLines prior)''')

# Use the original rows, traversal order and calls for the cold path. The customer and
# empty-order logic remains outside the boundary. A failed suffix is never replayed.
start = '        var totals = new Book.LineTotals();'
check = '        foreach (var issue in totals.Check(Data.Catalog, ledger.Current.Without(order)))'
guard = '''        global::Probe.Impact.Count("business.request");
        var now = prior.Session.Impact;
        var book = ledger.Current;
        var products = Data.Catalog;
        var id = order;
        if (lineSuccess && prior.Snapshot != null && prior.Products != null &&
            prior.Order == id && prior.Snapshot.TryGetTarget(out var previousBook) &&
            ReferenceEquals(previousBook, book) && prior.Products.TryGetTarget(out var previousCatalog) &&
            ReferenceEquals(previousCatalog, products) &&
            now.ChangeSince(prior.Point) is string change && !global::Probe.Rules.Affected(change))
        {
            prior.Point = now;
            global::Probe.Impact.Count("business.skip");
#if IMPACT_TRACE
            global::Probe.Impact.Count("business.factories-skipped", prior.Attempts);
            global::Probe.Impact.Count("business.rules-skipped", 4 * prior.Attempts);
'''
if mode == "wide":
    guard += '''            global::Probe.Impact.Count("business.rows-skipped", prior.Rows);
            global::Probe.Impact.Count("business.totals-skipped");
'''
guard += '''#endif
            yield break;
        }
        global::Probe.Impact.Count("business.fallback");
        prior.Point = default;
'''
source = replace(source, start, '        bool lineSuccess = true;\n' +
                 (guard if mode == "wide" else "") +
                 '        global::Probe.Impact.Count("business.totals");\n' + start)
site = '            var row = rows.ByKey(key);'
source = replace(source, site, '            global::Probe.Impact.Count("business.row");\n' + site)
failure = next(line for line in source.splitlines() if 'yield return row.Quantity.Problem(' in line)
source = replace(source, failure, '            {\n                lineSuccess = false;\n    ' + failure + '\n            }')
source = replace(source, check + '\n        {', (guard if mode == 'narrow' else '') +
                 check + '\n        {\n            lineSuccess = false;')
tail = '                yield return problem;\n        }'
source = replace(source, tail, tail + '''
        // No writes, message formatting or culture-dependent output in a successful suffix.
        // A weak target going away is a miss. Do not retain an old order book or catalogue.
        if (lineSuccess && now.ChangeSince(now) is not null)
        {
            if (prior.Snapshot == null) prior.Snapshot = new(book);
            else prior.Snapshot.SetTarget(book);
            if (prior.Products == null) prior.Products = new(products);
            else prior.Products.SetTarget(products);
            prior.Order = id;
#if IMPACT_TRACE
            prior.Attempts = totals.TrialAttempts;
            prior.Rows = rows.Count;
#endif
            prior.Point = now;
        }''')
view.write_text(source)
ledger.write_text(model)
