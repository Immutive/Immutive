"""Paired replay of six edits. Compare independent boundary oracles with a narrow adapter."""
from probe import P, here, command, build, expected, edge, replay, rev, z, json, time, tempfile, sys

repo, feed = [P(a).resolve() for a in sys.argv[1:]]
if not __debug__ or command(repo, "git", "rev-parse", "HEAD").strip()!=rev:
    raise RuntimeError("Run without -O on the pinned commit")
tests = repo/"products/StructuralView/tests/InvariantsContracts"
original = (tests/"Program.cs").read_text()
start = original.rindex("[GenerateInvariantFactory",0,original.index("internal sealed partial class Quantity"))
original = ("using System.ComponentModel.DataAnnotations;\nusing System.Globalization;\n"
            "using InvariantsContracts;\nusing Immutive.Invariants;\n"+original[start:original.index("namespace @switch",start)])
cases = [
  ("rename","int value) => value","int count) => count",False),
  ("equivalent","value > 0","value >= 1",False),
  ("tighten","value > 0","value > 1",True),
  ("expand","Range(1, 3)","Range(1, 4)",True),
  ("hole","value > 0","value > 0 && value != 2",True),
  ("reason","value > 0","value >= 0",True)]
report=[]
for name, pattern, replacement, different in cases:
    with tempfile.TemporaryDirectory() as folder:
        d=P(folder)
        assert original.count(pattern)==1
        (d/"Model.cs").write_text(original.replace(pattern,replacement))
        for f in [here/"Probe.csproj",here/"Program.cs",*tests.glob("Text*.resx")]:
            (d/f.name).write_bytes(f.read_bytes())
        program=(d/"Program.cs").read_text()
        # Skip the negative self-tests for this separate benchmark.
        start=program.index('    var contract = ReadContract')
        end=program.index('    return;',start)
        (d/"Program.cs").write_text(program[:start]+"""
    try { Console.WriteLine(JsonSerializer.Serialize(ReadContract(source))); }
    catch (NotSupportedException) { Console.WriteLine("null"); }
""" +program[end:])
        build_ms=build(d,feed,[])
        def test():
            rows=replay(d,edge)
            return [x for x in edge if rows["original",x]!=expected(x)]
        def query():
            data=json.loads(command(d,"dotnet","bin/Release/net11.0/Probe.dll","extract"))
            if data is None: return {"result":"UNSUPPORTED"}
            lo,hi,k=data
            x=z.BitVec("x",32)
            s=z.Solver()
            s.set(timeout=5000)
            s.add(z.Xor(z.And(x>=lo,x<=hi,x>k), z.And(x>=1,x<=3)))
            status=s.check()
            if status==z.unknown: raise RuntimeError(s.reason_unknown())
            if status==z.unsat:return {"result":"UNSAT","contract":data}
            w=s.model().eval(x).as_signed_long()
            got=replay(d,[w])["original",w][0]["ok"]
            assert got!=expected(w)[0]["ok"]
            return {"result":"SAT","contract":data,"witness":w}
        row={"edit":name,"before":pattern,"after":replacement,"build_ms":build_ms}
        ops=[("boundary",test),("query",query)]
        for key,action in ops[::(-1)**len(report)]:
            t=time.perf_counter()
            row[key]=action()
            row[key+"_ms"]=round((time.perf_counter()-t)*1000,2)
        assert bool(row["boundary"])==different
        assert row["query"]["result"]==dict(rename="UNSAT",tighten="SAT",expand="SAT").get(name,"UNSUPPORTED")
        report.append(row)
print(json.dumps(report,indent=2))
