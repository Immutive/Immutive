"""Two deliberately broken translations, independently replayed on saved C# observations."""
import json, sys, z3
from pathlib import Path
file=Path(sys.argv[1]) if len(sys.argv)>1 else Path(__file__).resolve().parents[1]/"evidence/quantity.json"
data=json.loads(file.read_text())
x=z3.BitVec("x",32)
r=z3.And(x>=1,x<=3)
p=x>0
def check(expression):
    solver=z3.Solver()
    solver.set(timeout=2000)
    solver.add(expression)
    result=solver.check()
    if result==z3.unknown: raise RuntimeError(solver.reason_unknown())
    return str(result)
for name,q,w in [("threshold",x>=0,0),("unsigned",z3.UGT(x,0),-1)]:
    acceptance=check(z3.Xor(z3.And(r,p),z3.And(r,q)))
    diagnostic=check(z3.And(x==w, z3.Xor(p,q)))
    if acceptance!="unsat" or diagnostic!="sat":raise RuntimeError(name)
    print(name,"acceptance XOR",acceptance,"predicate XOR at",w,diagnostic)
    for tag in ("main","release"):
        actual=data[tag]["observations"][str(w)][0]["errors"]
        translated=sum(z3.is_false(z3.simplify(z3.substitute(op,(x,z3.BitVecVal(w,32))))) for op in (r,q))
        if (len(actual),translated)!=(2,1): raise RuntimeError((tag,actual,translated))
        print(tag,"observed violations",len(actual),"translated violations",translated)
