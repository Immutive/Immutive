"""Compare first JIT compilations. Limit the report to Purity's operation dispatch."""
import re,sys
from pathlib import Path
names=('Examine','TryValidation','ValidateLoop','ValidateText','ValidationConversion','Unsupported','TryFrameworkValue','FrameworkProperty','FrameworkCreation','FrameworkOperator','ValidateProperty','ExamineOperator','ExaminePattern')
for f in sys.argv[1:]:
    methods={}
    for name,il,native in re.findall(r'JIT compiled Immutive.Purity.Inspection:(\w+)\(.*? IL size=(\d+), code size=(\d+)\]',Path(f).read_text()):
        if name in names or name.startswith('Examine'):
            methods.setdefault(name,(int(il),int(native)))
    if not {'Examine','TryValidation'}.issubset(methods):raise ValueError(f)
    print(Path(f).name, 'IL',sum(a for a,b in methods.values()), 'native',sum(b for a,b in methods.values()))
    for name,(il,code) in sorted(methods.items()):
        print(name,il,code)
