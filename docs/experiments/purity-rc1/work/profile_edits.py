"""Balanced diagnostic measurements on the candidate, separate from the release tests."""
import csv
from collections import Counter
import os
from pathlib import Path
from statistics import median
import shutil
import subprocess
import sys
import tempfile

here=Path(__file__).resolve().parent
root=Path(sys.argv[1]).resolve()/'products/Purity'
with tempfile.TemporaryDirectory() as tmp:
    dest=Path(tmp)
    shutil.copy2(here/'Profile.cs.txt',dest/'Program.cs')
    shutil.copy2(here/'Work.csproj',dest)
    shutil.copy2(root/'global.json',dest)
    changes={'Inspection.cs':('ScalarHelper','Helper'),'Inputs.cs':('ScalarStorage','Storage')}
    for f in (root/'src/Immutive.Purity').glob('*.cs'):
        code=f.read_text()
        if f.name in changes:
            field,switch=changes[f.name]
            old='contracts.'+field+' is { } proof'
            if code.count(old)!=1:
                raise ValueError(old)
            code=code.replace(old,'Hits.'+switch+' && '+old)
        (dest/f.name).write_text(code)
    subprocess.run(['dotnet','build','-c','Release','-m:1','--disable-build-servers','-p:NuGetAudit=false'],
                   cwd=dest,check=True)
    data=subprocess.check_output(['dotnet','bin/Release/net11.0/Work.dll'],cwd=dest,text=True,
        env={**os.environ,'DOTNET_PROCESSOR_COUNT':'2','DOTNET_TieredCompilation':'0'})
    rows=list(csv.DictReader(data.splitlines()))
    assert len(rows)==128
    print('| 件数 | 修正 | 本体 | 型 | 文書 ms | 全体 ms | 文書 KiB | 全体 KiB |')
    print('|---:|---|---|---|---:|---:|---:|---:|')
    for n in ('8','128'):
        for edit in ('clock','restore'):
            for helper,storage in ('00','01','10','11'):
                subset=[r for r in rows if (r['callers'],r['edit'],r['helper'],r['storage'])==(n,edit,helper,storage)]
                assert Counter(int(r['position']) for r in subset)=={k:2 for k in range(4)}
                assert sorted(int(r['round']) for r in subset)==list(range(8))
                def value(key):
                    divisor=1024 if key.endswith('bytes') else 1
                    return f'{median(float(r[key]) for r in subset)/divisor:.3f}'
                print('| '+' | '.join([n,edit,helper,storage]+[value(k) for k in
                                        ('doc_ms','full_ms','doc_bytes','full_bytes')])+' |')
    (here/'profiles.csv').write_text(data)
