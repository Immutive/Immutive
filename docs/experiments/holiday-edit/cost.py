"""Report submitted increments. Keep repair effort rather than diffing only endpoints."""
import csv, difflib, sys
from pathlib import Path
lab=Path(__file__).parent
table={r['stage']:r for r in csv.DictReader((lab/'results/effort.csv').open())}
out=csv.writer(sys.stdout,lineterminator='\n')
out.writerow(['stage','seconds','files','add','delete','churn','source_lines','paths'])
def lines(p):
    return [s.strip() for s in p.read_text().splitlines() if s.strip() and not s.strip().startswith('//')]
for a in 'RABCXY':
    prev={}
    stages=['3'] if a in 'XY' else ['0','1','2','2r','3']
    for s in stages:
        key=a+s
        if key=='R0':continue
        d=lab/'submissions'/key
        if not d.exists():continue
        files={p.name:lines(p) for p in d.glob('*.cs')}
        if a=='R':files['upstream partial modifier']=['partial']
        if a=='C':files['project reference']=['Immutive.ValueCollections']
        add=delete=0
        paths=[]
        for f in sorted(set(prev)|set(files)):
            b=prev.get(f,[])
            c=files.get(f,[])
            if b==c:continue
            paths.append(f)
            for tag,i,j,u,v in difflib.SequenceMatcher(None,b,c,autojunk=False).get_opcodes():
                if tag!='equal':
                    add+=v-u
                    delete+=j-i
            if f=='upstream partial modifier':delete+=1
        out.writerow([key,table.get(key,{}).get('elapsed_s',''),len(paths),add,delete,add+delete,sum(map(len,files.values())),' '.join(paths)])
        prev=files
