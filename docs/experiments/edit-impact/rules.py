"""Translate compiler-bound Invariants argument lists to column paths for three reviewed query shapes."""
from pathlib import Path
import re,sys
from setup import source

def only(pattern, s):
    value, = re.findall(pattern,s,re.S)
    return value

def inputs(app, model, folder):
    # Produce a set of StructuralView paths for each factory argument, in parameter order.
    if app == 'factory':
        row, rows, expr, args = only(r'foreach \(var (\w+) in draft\.(\w+)\)\s*\{\s*int total = (.*?);\s*if \(!\w+.TryCreate\((.*?), out',model)
        table, alias = only(r'draft\.(\w+)\.Where\((\w+) =>',expr)
        sources = {table+'.'+x for x in re.findall(alias+r'\.(\w+)',expr)}
        sources.update(rows+'.'+x for x in re.findall(row+r'\.(\w+)',expr))
        # Both the shift key and the break fields affect group membership.
        assert sources == {'Shifts.Id','Breaks.ShiftId','Breaks.Start','Breaks.End'}
        return [sources if a=='total' else {rows+'.'+only(row+r'\.(\w+)$',a)} for a in args.split(', ')]
    if app == 'configuration':
        rules = (folder/'DraftRules.cs').read_text()
        group = only(r'var pool = fields\.(\w+);',rules)
        table = only(r'var rows = fields\.(\w+);',rules)
        col = only(r'check.Add\(key, row.\w+.Value, Read\(row\.(\w+)\)\);',rules)
        # Follow actual argument order through the primary constructor and the Inputs projection.
        direct = re.findall(r'Read\(pool\.(\w+)\)',rules)
        names = only(r'class QueueValidation\(int\? (\w+), int\? (\w+), int count\)',model)
        assert len(direct)==2 and 'sum += slots;' in model and 'input.Check()' in model
        bind = dict(zip(names,({group+'.'+x} for x in direct)))
        bind['sum']={table+'.'+col,table+'.Id'}
        prop = re.findall(r'int\? (\w+)',only(r'record struct Inputs\(([^)]+)\)',model))
        sources = dict(zip(prop,only(r'new Inputs\(([^)]+)\);',model).split(', '),strict=True))
        return [bind[sources[name]] for name in re.findall(r'(\w+) \?\? -1',only(r'Budget.TryCreate\((.*?), out',model))]
    if app == 'business':
        rules=(folder/'Workspace.razor').read_text()
        ledger=(folder/'Ledger.cs').read_text()
        table = only(r'var rows = f\.(\w+);',rules)
        sku,units = re.findall(r'row\.(\w+)\.TryGetInputValue',only(r'totals.Include\((.*?)\)\)',rules))
        # Catalog lookup and reservations use the group key. Session paths cannot prove
        # unchanged external inputs. These also require snapshot identity and order id guards.
        assert 'totals[sku]' in ledger and 'basis.Reserved.GetValueOrDefault(sku)' in ledger
        group={table+'.'+sku,table+'.Id'}
        links={'p.OnHand':group,'taken':group,'quantity': group | {table+'.'+units}}
        return [links[a] for a in only(r'Allocation.TryCreate\((.*?), out',ledger).split(', ')]
    raise ValueError(app)

def plan(app, folder, proof):
    model=(folder/'Model.cs').read_text()
    bind=inputs(app,model,folder)
    # The previous generator probe emits verified flags even if diagnostics are suppressed.
    candidate, = (proof/'examples'/folder.name).glob('**/generated/Immutive.Invariants.Generator/**/*.Factory.g.cs')
    proof=candidate.read_text()
    fields=re.findall(r'public int (\w+) \{ get; \}',model.split('GenerateInvariantFactory]',1)[1].split('\n}',1)[0])
    facts=dict(zip(fields,bind,strict=True))
    n=int(only(r'// proof immutable=True eligible=True rules=(\d+)',proof))
    rules=[x.split(',') for x in re.findall(r'// proof \d+ safe=True inputs=([\w,]+)',proof)]
    if len(rules)!=n or n!=(4 if app=='business' else 5) or [r[0] for r in rules[:3]]!=fields:
        raise ValueError('Do not lower an unproven group')
    paths=[set().union(*(facts[x] for x in rule)) for rule in rules]
    # Include known independent columns explicitly. Unrecognized, structural and
    # malformed paths must conservatively invalidate the full group.
    records={k:v for k,v in re.findall(r'public sealed record (\w+)\((.*?)\);', model.split('public sealed partial record')[0] if app!='business' else model,re.S)}
    def columns(row):
        return re.findall(r'(?:^|,\s*)(?:\[.*?\]\s*)?([\w<>]+) (\w+)',re.sub(r'\s+',' ',records[row]).strip())
    edits=set()
    for typ,key in columns('Draft'):
        child=typ.replace('ImmutableArray<','').rstrip('>')
        if child in records:
            edits.update(key+'.'+k for _,k in columns(child))
        else: edits.add(key)
    if any(not p or not p<=edits for p in paths): raise ValueError((edits,paths))
    mask={k:sum(1<<i for i,deps in enumerate(paths) if k in deps) for k in sorted(edits)}
    return rules,mask

def emit(rules,mask):
    arms=''.join(f'            "{k}" => {v},\n' for k,v in mask.items())
    return '''#nullable enable
namespace Probe;
internal static class Rules
{
    internal static int Mask(string? change) => change switch
    {
            "" => 0,
''' + arms + f'''            _ => {(1<<len(rules))-1}
    }};
    internal static bool Affected(string? change) => Mask(change) != 0;
    internal static int AffectedCount(string? change) =>
        System.Numerics.BitOperations.PopCount((uint)Mask(change));
}}
'''
