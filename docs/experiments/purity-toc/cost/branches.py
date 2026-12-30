"""Report the changing denominator. Cobertura describes instrumented paths."""
import re
import sys
import xml.etree.ElementTree as ET

names={'Examine','TryValidation','TryFrameworkValue','ValidateLoop','ValidateText',
    'ValidationConversion','ValidateProperty','Unsupported','FrameworkProperty','FrameworkCreation'}
for version,file in zip(['rc.1','rc.2'],sys.argv[1:],strict=True):
    root=ET.parse(file).getroot()
    print(version)
    print('all',root.get('branches-covered'),root.get('branches-valid'))
    hits=total=0
    for method in root.findall(".//class[@name='Immutive.Purity.Inspection']/methods/method"):
        name=method.get('name')
        if name not in names and not name.startswith('Examine'):continue
        rows=[tuple(map(int,re.search(r'\((\d+)/(\d+)\)',a.get('condition-coverage')).groups()))
              for a in method.findall('./lines/line') if a.get('branch')=='True']
        h=sum(x[0] for x in rows)
        t=sum(x[1] for x in rows)
        hits+=h
        total+=t
        print(name,h,t)
    print('dispatch',hits,total)
