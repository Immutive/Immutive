"""Offline consumer of two separately cached packages. Run under python3 without -O."""
import hashlib, json, os, pathlib, statistics, subprocess, sys, tempfile, time, zipfile
from xml.etree import ElementTree as ET
import z3 as z

P = pathlib.Path
here = P(__file__).resolve().parent
rev = "993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14"
relsha = "af53fd73c530ba2e5295454cf2cfee72e8179c63c3399ccd9127f3edb7703a0b"
edge = [-2**31, -1, 0, 1, 2, 3, 4, 2**31-1]
def sha(data):
    return hashlib.sha256(data).hexdigest()

def command(d, *args):
    return subprocess.check_output(args, cwd=d, text=True, env={**os.environ, "DOTNET_TieredCompilation":"0"})

def solve(contract):
    lo, hi, k = contract
    start = time.perf_counter()
    x, l, h = z.BitVecs("x l h", 32)
    r, p = z.And(lo <= x, x <= hi), x > k
    a = z.And(r, p)
    queries = [
        ("nonempty", a, True),
        ("contradiction", z.And(a, x <= k), False),
        ("range_does_not_imply_positive", z.And(r, z.Not(p)), False),
        ("drop_acceptance_diff", z.Xor(a, r), False),
        ("drop_diagnostic_diff", z.Not(p), True),
        ("reversed_labels_diff", z.And(z.Not(r), z.Not(p)), True),
        ("strict_diff", z.Xor(a, z.And(lo <= x, x < hi, p)), True),
        ("strict_admits_new", z.And(z.Not(a), lo <= x, x < hi, p), False),
        ("unprotected_increment", z.And(a, z.Not(z.And(lo <= x+1, x+1 <= hi, x+1 > k))), True),
        ("protected_increment", z.And(a, x < hi, z.Not(z.And(lo <= x+1, x+1 <= hi, x+1 > k))), False),
        ("checked_sub_overflow", z.Not(z.BVSubNoUnderflow(x,z.BitVecVal(lo,32),True)), True),
        ("masked_range_acceptance", z.Xor(a,z.And(p,z.Or(r,(x & 0xffff)==1))), True),
        ("literal_unsigned_diff", z.Xor(z.Not(r), z.UGT(x-lo, z.BitVecVal(hi-lo,32))), False),
        ("universal_unsigned_diff", z.And(l<=h,z.Xor(z.Or(x<l,x>h), z.UGT(x-l,h-l))), False)]
    rows = {}
    built = time.perf_counter()
    for name, condition, sat in queries:
        s = z.Solver()
        s.set(timeout=5000)
        s.add(condition)
        t = time.perf_counter()
        result = s.check()
        row = dict(result=str(result), solve_ms=1000*(time.perf_counter()-t))
        if result == z.unknown:
            raise RuntimeError((name, s.reason_unknown()))
        assert (result == z.sat) == sat, (name, row)
        if sat:
            row["x"] = s.model().eval(x).as_signed_long()
        rows[name] = row
    return dict(queries=rows, formula_ms=1000*(built-start), total_ms=1000*(time.perf_counter()-start))

def source_and_mutations(d, declaration, generated):
    seq = generated.index("        if (@Value < 1 || @Value > 3)")
    second = generated.index("        if (!global::Quantity.@Positive(@Value))")
    end = generated.index("        if (errors is not null)", second)
    first, last = generated[seq:second], generated[second:end]
    cond = "@Value < 1 || @Value > 3"
    variants = {
        "drop": first,
        "reverse": last+first,
        "wrong_member": first+last.replace('["Value"]','["Other"]'),
        "strict": first.replace("> 3", ">= 3")+last,
        "checked": first.replace(cond,"checked(@Value - 1) < 0 || @Value > 3")+last,
        "masked": first.replace(cond,"("+cond+") && (@Value & 65535) != 1")+last,
        "unsigned": first.replace(cond,"unchecked((uint)(@Value - 1)) > 2u")+last,
        "lower": first.replace("@Value < 1", "@Value < 0")+last,
        "label": first.replace("RangeAttribute(1, 3)", "RangeAttribute(1, 2)")+last,
        "product": first.replace(cond,"unchecked(@Value * (@Value - 4)) >= 0")+last,
        "pattern": first.replace(cond,"@Value is < 1 or > 3")+last,
        "normal": first.replace(cond,"@Value > 3 || @Value < 1")+last,
    }
    assert len(set(variants.values()) | {first+last}) == 13
    # Keep type.Name == Quantity for resource lookup. Strip marker and invariant
    # attributes on copies only. These simulate post-generator changes.
    plain = '\n'.join(line for line in declaration.splitlines()
                      if not line.strip().startswith(("[GenerateInvariantFactory","[Invariant(")))
    code = ["#nullable enable", "using System.ComponentModel.DataAnnotations;", "using InvariantsContracts;"]
    for name, checks in variants.items():
        body = (generated[:seq] + checks + generated[end:]).replace("global::Quantity", f"global::V{name}.Quantity")
        code.extend([f"namespace V{name} {{", plain, body, "}"])
    (d/"Variations.cs").write_text("\n".join(code))
    return list(variants)

def build(d, feed, names):
    actions = []
    for name in ["original"] + names:
        cls = ("global::" if name=="original" else f"V{name}.")+"Quantity"
        actions.append(f'''new Case("{name}",
        x => {{ bool valid = {cls}.TryCreate(x,out var m,out var errors); return (valid,m?.Value,errors); }},
        x => {cls}.Create(x).Value,
        x => {cls}.TryCreate(x,out var m,out var errors) ? m.Value : -errors.Count)''')
    (d/"Cases.cs").write_text('internal static class Cases { public static Case[] All() => [\n'+
                             ',\n'.join(actions)+'\n]; }')
    t=time.perf_counter()
    # Separate package directories even though the ID and version match.
    log = subprocess.run(["dotnet","build","-c","Release","-m:1","-p:NuGetAudit=false",
           "-p:RestoreSources="+str(feed),"-p:RestorePackagesPath="+str(d/"cache")],
           text=True,cwd=d,stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
    if log.returncode: raise RuntimeError(log.stdout)
    return round(1000*(time.perf_counter()-t),2)

def expected(x):
    errors=[]
    if x not in (1,2,3):
        errors.append("RangeAttribute|Value|個数は1～3です。|Count must be between 1 and 3.")
    if x <= 0:
        errors.append("RangeAttribute|Value|単位は {個} です。|Units {pcs}.")
    return (dict(ok=not errors, value=None if errors else x, errors=errors),
            dict(exception="InvariantException", errors=errors) if errors else dict(value=x))

def replay(d, samples):
    raw=command(d,"dotnet","bin/Release/net11.0/Probe.dll","test",*map(str,samples))
    return {(r["Name"],r["x"]):(r["attempt"],r["create"]) for r in map(json.loads,raw.splitlines())}

def scores(rows,names,samples):
    def key(pair,depth):
        attempt, create = pair
        if depth=="accept": return attempt.get("ok"),create.get("exception")
        if depth=="shape":
            return [dict(r,errors=[s.split("|")[:2] for s in r.get("errors",[])]) for r in pair]
        return pair
    return {level:[name for name in names if any(key(rows[name,x],level)!=key(expected(x),level)
                                                for x in samples)] for level in ("accept","shape","full")}

def experiment(d, repo, feed, label):
    tests = repo/"products/StructuralView/tests/InvariantsContracts"
    path=feed/"Immutive.Invariants.1.0.0.nupkg"
    with zipfile.ZipFile(path) as package:
        digest=sha(path.read_bytes())
        nuspec=ET.fromstring(package.read("Immutive.Invariants.nuspec"))
        commit=nuspec.find(".//{*}repository").get("commit")
        binaries={n:sha(package.read(n)) for n in package.namelist() if n.endswith(".dll")}
    assert (commit==rev if label=="main" else digest==relsha)
    fixture=(tests/"Program.cs").read_text()
    start=fixture.rindex("[GenerateInvariantFactory",0,fixture.index("internal sealed partial class Quantity"))
    declaration=fixture[start:fixture.index("namespace InvariantsContracts",start)]
    usings='using System.ComponentModel.DataAnnotations;\nusing System.Globalization;\nusing InvariantsContracts;\nusing Immutive.Invariants;\n'
    model=usings+fixture[start:fixture.index("namespace @switch",start)]
    (d/"Model.cs").write_text(model)
    for f in [here/"Probe.csproj",here/"Program.cs",*tests.glob("Text*.resx")]:
        (d/f.name).write_bytes(f.read_bytes())
    build_ms=build(d,feed,[])
    cached=list((d/"cache").rglob("*.nupkg"))
    assert len(cached)==1 and sha(cached[0].read_bytes())==digest
    for key, fingerprint in binaries.items():
        assert sha((cached[0].parent/key).read_bytes())==fingerprint
    files=list((d/"obj").rglob("*Quantity*g.cs"))
    assert len(files)==1
    generated=files[0].read_bytes()
    base= d/"bin/Release/net11.0"
    assert sha((base/"Immutive.Invariants.dll").read_bytes())==binaries["lib/net10.0/Immutive.Invariants.dll"]
    consumer=sha((base/"Probe.dll").read_bytes())
    extractions=[json.loads(command(d,"dotnet",str(base/"Probe.dll"),"extract")) for _ in range(5)]
    assert all(r["contract"]==[1,3,0] and r["unsupported"]==3 for r in extractions)
    proofs=[solve(extractions[0]["contract"]) for _ in range(5)]
    witnesses={q:r["x"] for q,r in proofs[0]["queries"].items() if "x" in r}
    samples=sorted(set(edge+list(witnesses.values())+[witnesses["unprotected_increment"]+1]))
    real=replay(d,samples)
    assert len(real)==len(samples) and all(real["original",x]==expected(x) for x in samples)
    summary=dict(package=digest,commit=commit,files=binaries,consumer=consumer,model=sha(model.encode()),
                 generated=sha(generated),generated_lines=len(generated.splitlines()),build_ms=build_ms,extract=extractions,solver=proofs,
                 observations={x:real["original",x] for x in samples})
    if label=="release": return summary
    names=source_and_mutations(d,declaration,generated.decode("utf-8-sig"))
    summary["mutant_build_ms"]=build(d,feed,names)
    assert files[0].read_bytes()==generated
    # Score later mutations with a frozen corpus; only then add reviewer inputs.
    frozen = edge + [1073741825]
    durations = {"edge":[],"solver_plus_edge":[]}
    for i in range(5):
        for key, suite in [("edge",edge), ("solver_plus_edge",frozen)][::(-1)**i]:
            begin=time.perf_counter()
            tests=replay(d,suite)
            scores(tests,names,suite)
            durations[key].append(1000*(time.perf_counter()-begin))
    summary["replay_process_ms"]=durations
    rows=replay(d,sorted(set(samples + frozen + [5,65536])))
    assert all(rows["original",x]==real["original",x] for x in samples)
    summary["holdout"]={key:scores(rows,names[7:11],s) for key,s in
        [("boundary",edge),("frozen",frozen),("review",frozen+[5,65536])]}
    assert summary["holdout"]["review"]["full"]==["lower","label","product"]
    summary["scores"]={key:scores(rows,names[:7]+["normal"],s) for key,s in
        [("two_examples",[0,2]),("boundary",edge),("with_solver",samples)]}
    assert summary["scores"]["with_solver"]["full"]==names[:6]
    for name,x in witnesses.items():
        if name=="nonempty": assert rows["original",x][0]["ok"]
        elif name=="unprotected_increment": assert rows["original",x][0]["ok"] and not rows["original",x+1][0]["ok"]
        else:
            mutation={"drop_diagnostic_diff":"drop","reversed_labels_diff":"reverse","strict_diff":"strict",
                      "checked_sub_overflow":"checked","masked_range_acceptance":"masked"}[name]
            assert rows[mutation,x]!=expected(x)
    summary["replayed"]=witnesses
    summary["changes"]={name:{x:rows[name,x] for x in sorted(set(samples+frozen+[5,65536])) if rows[name,x]!=expected(x)} for name in names}
    bench=list(map(json.loads,command(d,"dotnet",str(base/"Probe.dll"),"bench").splitlines()))
    assert len(bench)==48
    summary["bench"]=bench
    for inputs,checksum in [([1,2,3,2],240000),([1,4,2,0],0)]:
        for name in ("original","unsigned"):
            group=[r for r in bench if r["inputs"]==inputs and r["Name"]==name]
            assert len(group)==12 and all(r["total"]==checksum for r in group)
    return summary

def main():
    if not __debug__: raise RuntimeError("assertions required")
    repo, feeds, output = [P(a).resolve() for a in sys.argv[1:]]
    assert command(repo,"git","rev-parse","HEAD").strip()==rev
    assert not command(repo,"git","status","--porcelain","--untracked-files=no").strip()
    report=dict(z3=z.get_version_string(),sdk=command(here,"dotnet","--version").strip())
    for label in ("main","release"):
        with tempfile.TemporaryDirectory() as folder:
            report[label]=experiment(P(folder),repo,feeds/label,label)
        output.write_text(json.dumps(report,indent=2,ensure_ascii=False)+"\n")
    assert report["main"]["package"]!=report["release"]["package"]
    assert report["main"]["observations"]==report["release"]["observations"]
    print(report["main"]["scores"])
    print("Equal generated bytes:",report["main"]["generated"]==report["release"]["generated"])
    print("All checks passed.")
if __name__=="__main__": main()
