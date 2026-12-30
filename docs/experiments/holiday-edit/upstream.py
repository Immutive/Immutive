"""Run the fixed upstream subset on the same DLL as the independent checks."""
import csv, hashlib, sys, subprocess, xml.etree.ElementTree as ET
from pathlib import Path
def data(file):
    tree=ET.parse(file)
    rows=tree.findall('.//{*}UnitTestResult')
    return sorted((t.get('testName'),t.get('outcome')) for t in rows)
reference=data('selected/TestResults/base.trx')
print('base',len(reference),sum(x[1]=='Passed' for x in reference),flush=True)
assert any(r[1]=='Passed' for r in reference)
for key in sys.argv[1:]:
    folder=Path('out')/key
    path=folder/'run'
    assert (path/'Quartz.dll').read_bytes()==(folder/'checks/bin/Release/net10.0/Quartz.dll').read_bytes()
    with (folder/'upstream.log').open('w') as f:
        p=subprocess.run(['dotnet','vstest',str(path/'Quartz.Tests.Unit.dll'),'--Logger:trx;LogFileName=tests.trx',
        '--ResultsDirectory:'+str(folder.resolve())],stdout=f,stderr=subprocess.STDOUT)
    results=data(folder/'tests.trx')
    passed=sum(x[1]=='Passed' for x in results)
    print(key,passed,'of',len(results),'same',results==reference,'exit',p.returncode,flush=True)
    with (folder/'upstream.csv').open('w') as f:
        csv.writer(f,lineterminator='\n').writerow([key,len(results),passed,len(results)-passed,results==reference,p.returncode])
    if results!=reference:print('differences',list(set(results)-set(reference))[:4])

