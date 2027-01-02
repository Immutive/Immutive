"""python3 -B check_storage_peers.py SDK_DIR bases60.tsv > peers60.tsv
Check which external ancestry edges can be accounted for by another frozen
image. Treat friend declarations as metadata only. No signature validation
or runtime binding is inferred from an AssemblyRef identity match.
"""
import hashlib
from check_storage_bases import *

def identity(pe):
    asm=pe.row(32,1)
    assert not asm[8] and asm[5] in [0,1]
    k=pe.blob(asm[6])
    # Standard public key token derivation, only for identifying a reference.
    token=hashlib.sha1(k).digest()[-8:][::-1] if asm[5]&1 else k
    return pe.text(asm[7]),asm[1:5],token

def refs(pe):
    result=set()
    for i in range(1,pe.n[35]+1):
        a=pe.row(35,i)
        if not a[4] and not a[7]:
            result.add((pe.text(a[6]),a[:4],pe.blob(a[5])))
    return result

def friends(pe):
    for j in range(1,pe.n[12]+1):
        owner,ctor,blob=pe.row(12,j)
        if owner!=46 or ctor%8!=3:
            continue
        t=pe.row(10,ctor//8)[0]
        if t%8!=1 or type_name(pe,1,t//8)!='System.Runtime.CompilerServices.InternalsVisibleToAttribute':
            continue
        raw=pe.blob(blob)
        assert raw[:2]==b'\x01\0'
        it=iter(raw[2:]);length=compressed(it)
        text=bytes(next(it) for _ in range(length)).decode()
        yield text.replace(' ','').lower()

def info(pe):
    nested={a:b for a,b in (pe.row(41,i) for i in range(1,pe.n[41]+1))}
    def qualified(i):
        return (qualified(nested[i])+'+' if i in nested else '')+type_name(pe,2,i)
    names={qualified(i):i for i in range(1,pe.n[2]+1)}
    arity=Counter(pe.row(42,i)[2]//2 for i in range(1,pe.n[42]+1) if not pe.row(42,i)[2]%2)
    asm=pe.row(32,1)
    key=pe.blob(asm[6])
    friend=(pe.text(asm[7])+(',PublicKey='+key.hex() if key else '')).lower()
    return pe,names,arity,friend,set(friends(pe)),refs(pe)

def main(sdk,path):
    allpe={name:info(pe) for g,name,pe in images(sdk)}
    assert len(allpe)==43
    out=csv.writer(sys.stdout,delimiter='\t',lineterminator='\n')
    for i,r in enumerate(rows(path)):
        if i==0:
            out.writerow([*r.keys(),'link','peerdef','peerroot','peerpath'])
        link='absent'
        peerdef=peerroot=peerpath='-'
        if r['property']=='-' or r['input']=='static' or r['reachesObject']=='1':
            continue
        if r['assembly'] in allpe:
            pe,names,arity,_,grants,_=allpe[r['assembly']]
            _,_,_,app,_,references=allpe[r['image']]
            if identity(pe) not in references:
                link='identity'
            elif r['root'] not in names:
                link='missing'
            else:
                rid=names[r['root']]
                peerdef=f'{0x02000000+rid:08X}'
                access=pe.row(2,rid)[0]&7
                link='public' if access==1 else 'friend' if access==0 and app in grants else 'nested' if access>1 else 'internal'
                _,_,_,_,_,peerroot,local,peerpath=chain(pe,rid,arity)
                if not local:
                    link+='-open'
        out.writerow([*r.values(),link,peerdef,peerroot,peerpath])

if __name__=='__main__':
    main(*map(Path,sys.argv[1:]))
