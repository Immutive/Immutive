"""python3 -B check_storage_bases.py SDK_DIR TRACE BASELINE ORIGINS > bases60.tsv
Inspect cal60 unresolved roots across the pinned 43 PE files only. All
prefixes are conditional on the direct-entry validity assumptions. No type
resolution, external loading, or inference of generic argument constraints.
"""
from bisect import bisect_right
from collections import Counter, defaultdict
from pathlib import Path
import csv
import sys

from check_netstandard import compressed, digest, rows, key, signature
from expected_calls import images
from expected_receivers import prefix


def frozen(path, sha):
    assert digest(path.read_bytes()) == sha
    return rows(path)


def population(trace_path, baseline, origins_dir):
    trace = frozen(trace_path, '136f197927e15c4632066124dd6916752e346ca4fd43410e5af5445cf2990af4')
    targets = {key(r) for r in trace if r['limit']=='2000' and r['image']!='MathNet.Numerics'
               and r['reason']=='Unresolved direct-entry base type'}
    assert len(targets)==10823
    records = defaultdict(dict)
    origins = {}
    for folder,labels,sha,pin in (
        ('known','known.tsv','c0aef880a2d96534eeb3545b8e6ed39dfd84014b7ae8768a3b018b5e32c3fcee',
         '7d5699607b3e113312b8b426f36ac39613fe127592cfdd6eff098047e5f18f8c'),
        ('extra','extra.tsv','473780d8180b7eefdcc3890da7fcb643d3c64b8f32065d870e72b3ec5fa5f3b1',
         'bdce57a8fdd77c5afffa9d058b5d7517d67bf62713203df9bd29ce8a3e4522d9'),
        ('stored','stored.tsv','64eedbe56827d6886671cae0292b0e1542108de470869bf125705c2e550e9938',
         'c76415d6299f59b67396dbe233d837bbda3b66ef441c9f417097251104d87787'),
    ):
        for r in frozen(origins_dir/labels,sha):
            if key(r) in targets:
                origins[key(r)] = r
        for r in frozen(baseline/folder/'demand.tsv',pin):
            if key(r) in targets and r['limit']=='2000':
                records[key(r)][r['property']] = ('incomplete' if int(r['cuts'])<0 else
                    'whole' if r['result']!='Unknown' else 'partial' if r['body']=='Proved' else 'missing')
    assert targets==records.keys()==origins.keys()
    return records,origins


def concrete(pe, generics):
    # First non-abstract descendant through ordinary local TypeDefs, even if
    # its common base is unresolved. This reproduces the candidate selection.
    result = {}
    for rid in range(1,pe.n[2]+1):
        flags, _, _, base, *_ = pe.row(2,rid)
        if flags & 0x10B0 or 2*rid in generics:
            continue
        while base and not base % 4:
            parent = base // 4
            flags, _, _, base, *_ = pe.row(2,parent)
            if flags & 0x1030 or 2*parent in generics:
                break
            if flags & 0x80:
                result.setdefault(parent,rid)
    return result


def type_name(pe, table, index):
    _, name, ns, *_ = pe.row(table,index)
    return (pe.text(ns)+'.' if ns else '') + pe.text(name)


def chain(pe, owner, arity):
    # Read the generic class definition from TypeSpec without treating a
    # local head as proof that the rest of the ancestry is local.
    first = None
    path = [f'{0x02000000+owner:08X}']
    steps = specs = 0
    for _ in range(pe.n[2]):
        flags, _, _, base, *_ = pe.row(2,owner)
        assert not flags & 0x1030 and base
        if base%4==2:
            raw = pe.blob(pe.row(27,base//4)[0])
            assert raw.startswith(b'\x15\x12'),raw.hex()
            it = iter(raw[2:])
            base = compressed(it)
            count = compressed(it)
            assert count and base%4<2
            specs += 1
            path.append('spec:'+raw.hex())
            if base%4==0:
                assert arity[base//4]==count
            first = first or ('TypeSpec/TypeDef' if base%4==0 else 'TypeSpec/TypeRef',
                              type_name(pe,2-base%4,base//4))
        if base%4==0:
            steps += 1
            owner = base//4
            path.append(f'{0x02000000+owner:08X}')
            continue
        assert base%4==1
        name = type_name(pe,1,base//4)
        scope = pe.row(1,base//4)[0]
        while scope%4==3:
            name = type_name(pe,1,scope//4)+'+'+name
            scope = pe.row(1,scope//4)[0]
        assert scope%4==2
        a = pe.row(35,scope//4)
        assembly = pe.text(a[6])
        identity = (assembly,pe.blob(a[5]).hex())
        local = name=='System.Object' and not a[4] and not a[7] and (
            identity in [('System.Runtime','b03f5f7f11d50a3a'),('System.Private.CoreLib','7cec85d7bea7798e')] or
            identity==('mscorlib','b77a5c561934e089') and a[:4]==(4,0,0,0) or
            identity==('netstandard','cc7b13ffcd2ddd51') and a[:4]==(2,0,0,0))
        path.append(assembly+'/'+name)
        return (*(first or ('TypeRef',name)),steps,specs,assembly,name,int(local),','.join(path))
    raise ValueError('Cyclic ancestry')


def access(pe, rid, owner, fields, generics):
    # Treat the static entry like a static target whose explicit arguments
    # are all distinct from this. It has no implicit receiver.
    _, _, flags, _, sig, _ = pe.row(6,rid)
    args = None
    if flags & 16:
        try:
            args = [False] * signature(pe,pe.blob(sig),False)[0]
        except ValueError:
            return
    event = prefix(pe,rid,generics,args)
    if not event:
        return
    call, target = -1, 0x06000000+rid
    if event[1]==0x28:
        call, _, target, stack = event
        child = target & 0xFFFFFF
        if target>>24!=6 or bisect_right(pe.starts,child)!=owner:
            return
        event = prefix(pe,child,generics,stack)
        if not event:
            return
    offset, op, field, stack = event
    index = field & 0xFFFFFF
    if field>>24!=4 or bisect_right(fields,index)!=owner:
        return
    write, shared = op in (0x7D,0x80), op in (0x7E,0x80)
    flags = pe.row(4,index)[0]
    if flags & 64 or bool(flags&16)!=shared or write and flags&32:
        return
    if write:
        stack.pop()
    if not shared and not stack.pop():
        return
    return 'write' if write else 'read',call,f'{target:08X}',offset,f'{field:08X}',int(shared)


def main(sdk, trace, baseline, directory):
    records,origins = population(trace, baseline, directory)
    w = csv.writer(sys.stdout,delimiter='\t',lineterminator='\n')
    w.writerow('group image token method owner receiver input attribute first base localEdges specs assembly root reachesObject path read write property call target offset field shared status'.split())
    count = 0
    for group,image,pe in images(sdk):
        arity = Counter(pe.row(42,i)[2]//2 for i in range(1,pe.n[42]+1) if not pe.row(42,i)[2]%2)
        generics = {pe.row(42,i)[2] for i in range(1,pe.n[42]+1)}
        derived = concrete(pe,generics)
        fields = [pe.row(2,i)[4] for i in range(1,pe.n[2]+1)]
        for rid in range(1,pe.n[6]+1):
            k = group,image,f'{0x06000000+rid:08X}'
            if k not in records:
                continue
            count += 1
            owner = bisect_right(pe.starts,rid)
            assert int(origins[k]['owner'],16)==0x02000000+owner
            _,_,flags,name,*_ = pe.row(6,rid)
            static = bool(flags&16)
            exact = owner if static else derived.get(owner,owner)
            assert static or not pe.row(2,exact)[0]&128
            typ = 'static' if static else 'direct' if owner==exact else 'derived'
            fact = access(pe,rid,owner,fields,generics)
            status = records[k][fact[0]] if fact else '-'
            w.writerow([*k, type_name(pe,2,owner)+'.'+pe.text(name),origins[k]['owner'],
                '-' if static else f'{0x02000000+exact:08X}',typ,origins[k]['attribute'],
                *chain(pe,exact,arity), records[k]['read'],records[k]['write'],*(fact or ['-']*6),status])
    assert count==len(records)


if __name__=='__main__':
    main(*map(Path,sys.argv[1:]))
