"""Separate compiler-reported time for one small project. Never mixed into the release metrics."""
import os
import re
import sys
import tempfile
from hashlib import sha256
from pathlib import Path
from zipfile import ZipFile

product=Path(sys.argv[1]).resolve()/'products/Purity'
sys.path.insert(0,str(product/'eng'))
import performance as perf
packages={'baseline':Path(sys.argv[2]).resolve(),'package':Path(sys.argv[3]).resolve()}
os.environ.update(DOTNET_PROCESSOR_COUNT='4',NuGetAudit='false',DOTNET_CLI_UI_LANGUAGE='en-US',
                  DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1',DOTNET_CLI_USE_MSBUILD_SERVER='0')
with tempfile.TemporaryDirectory() as tmp:
    root=Path(tmp)
    perf.setup(root)
    orders=root/'orders'
    orders.mkdir()
    folders={}
    for arm,pkg in packages.items():
        print(pkg.name,sha256(pkg.read_bytes()).hexdigest(),flush=True)
        modules=root/(arm+'-files')
        modules.mkdir()
        with ZipFile(pkg) as archive:
            for dll in ('Immutive.Purity.Analyzers.dll','Immutive.Purity.CodeFixes.dll'):
                (modules/dll).write_bytes(archive.read('analyzers/dotnet/cs/'+dll))
        folders[arm]=perf.prepare(orders,arm,8)
    for f in folders['baseline'].glob('*.cs'):
        assert f.read_bytes()==(folders['package']/f.name).read_bytes()
    for pair in range(4):
        for arm in (['baseline','package'] if pair%2==0 else ['package','baseline']):
            project=folders[arm]
            output,meta=perf.invoke(project,*perf.BUILD[:-1],'-p:ReportAnalyzer=true','-v:diag')
            result=perf.run(project,project/'bin/Release'/perf.TARGET/'Consumer.dll')
            assert result.startswith('88,4,') and any((project/'obj/generated').rglob('*.cs'))
            print(pair,arm,f"elapsed={meta['elapsed_ns']/1e9:.3f} s",result)
            rows=[s.strip() for s in output.splitlines() if len(s)<340 and
                  ('Total analyzer execution time' in s or 'Total generator execution time' in s or
                   re.search(r'Immutive\.Purity\.(?:PurityAnalyzer|MarkerGenerator)\s*(?:\(PURE[0-9, A-Z]+\)\s*)?(\(TaskId:[0-9]+\))?$',s))]
            if not all(any(name in s for s in rows) for name in ('PurityAnalyzer','MarkerGenerator')):
                raise ValueError([s[:180] for s in output.splitlines() if 'Immutive.Purity' in s and len(s)<280][:8])
            print(*rows,sep='\n',flush=True)
