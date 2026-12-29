"""Linux, SDK 10. Build in a new empty directory. Use --reuse to skip builds."""
from concurrent.futures import ThreadPoolExecutor
import argparse, hashlib, os, shutil, statistics, subprocess, time, zipfile
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--out", required=True, type=Path)
parser.add_argument("--source", type=Path, help="NLedger checkout (2374b410486fb84d09c612db42dcbb54a3056830)")
parser.add_argument("--pythonnet", type=Path, help="pythonnet.3.0.0-preview2021-10-05.nupkg")
parser.add_argument("--feed", type=Path, help="local feed containing Immutive.Optimize")
parser.add_argument("--reuse", action="store_true")
parser.add_argument("--plain", action="store_true")
parser.add_argument("--paired", action="store_true", help="also test with concurrent starts to reduce clock drift")
parser.add_argument("--placebo", action="store_true", help="use the plain binary for both labels (noise control)")
parser.add_argument("--build-only", action="store_true")
parser.add_argument("--rounds", type=int, default=5)
parser.add_argument("--sizes", type=int, nargs="+", default=[128, 20000])
parser.add_argument("--tasks", nargs="+", choices=["balance", "register"], default=["balance", "register"])
parser.add_argument("--head", type=int, default=512, help="register transaction limit (0 for entire journal)")
args = parser.parse_args()
out = args.out.resolve()
here = Path(__file__).resolve().parent
modes = ["plain"] if args.plain else ["plain", "placebo" if args.placebo else "package"]
if args.paired:
    print("paired starts", modes, flush=True)
cli = "NLedger.CLI"
ext = "NLedger.Extensibility.Python"
hashes = {
    "NLedger": "c50ad9200f012f46bbbcc6ca541d0755e7285e433dbcf62b3a37f65ec8e4b090",
    cli: "28e90085f77c5d56f394db6e16ca5f23134ff5a1240c3fc23a7bc60fe6abd88c",
    ext: "3de41f0ad0130c60b8940946d597649ddbbce49ebefcd33e695934eff6fffea5",
}

def sha(blob):
    return hashlib.sha256(blob).hexdigest()

def prepare():
    if not args.source or not args.pythonnet or not (args.plain or args.feed):
        parser.error("Build requires --source, --pythonnet, and --feed (unless --plain)")
    out.mkdir(parents=True)
    source = args.source.resolve() / "Source"
    # Copy only verified sources. Do not run the upstream projects, Python, scripts or targets.
    for name, expected in hashes.items():
        digest = hashlib.sha256()
        for path in sorted((source / name).rglob("*.cs")):
            relative = path.relative_to(source)
            data = path.read_bytes()
            digest.update(relative.as_posix().encode() + b"\0" + hashlib.sha256(data).digest())
            dest = out / "src" / relative
            dest.parent.mkdir(exist_ok=True, parents=True)
            dest.write_bytes(data)
        if digest.hexdigest() != expected:
            parser.error(f"Unexpected {name} source set")
    init = (source / (ext + ".Module") / "src/ledger/__init__.py").read_bytes()
    if sha(init) != "494f6aeae5125e4a8fa75aa30307faca56b4cd7d76f232e1997b7d7da6a48308":
        parser.error("Unexpected Python module")
    (out / "src/__init__.py").write_bytes(init)
    if sha(args.pythonnet.read_bytes()) != "938a093330fa4dcffb896781548d7a1ee48782784ed007bb5b2f2dae2f831fc6":
        parser.error("Unexpected pythonnet package")
    with zipfile.ZipFile(args.pythonnet) as z:
        (out / "Python.Runtime.dll").write_bytes(z.read("lib/netstandard2.0/Python.Runtime.dll"))
    config = out / "NuGet.Config"
    config.write_text("<configuration><packageSources><clear/></packageSources></configuration>")
    for mode in modes:
        for name in hashes:
            folder = out / mode / name
            folder.mkdir(parents=True)
            shutil.copyfile(here / "Project.csproj", folder / (name + ".csproj"))
        def sdk(*cmd):
            subprocess.run(["dotnet", *cmd, "-m:1", "-p:UseSharedCompilation=false", f"-p:WithOptimizer={mode == 'package'}"], cwd=out/mode/cli, check=True)
        sdk("restore", "--configfile", config, "--source", args.feed.resolve() if args.feed else out,
            "-p:NuGetAudit=false")
        start = time.perf_counter()
        sdk("build", "--no-restore", "-c", "Release", "-v:q")
        elapsed = time.perf_counter() - start
        generated = {p: sum(f.stat().st_size for f in (out/mode/p/"obj/Release/net10.0/generated").rglob("*.cs")) for p in hashes}
        print(f"{mode} build={elapsed:.3f}s generated(B)={generated}", flush=True)

if out.is_relative_to(here.parents[3]) or args.rounds < 1 or min(args.sizes) < 1 or args.head < 0:
    parser.error("Use an external work directory and positive counts")
os.environ.update(NUGET_PACKAGES=str(out/"packages"), DOTNET_CLI_TELEMETRY_OPTOUT="1",
                  DOTNET_NOLOGO="1", TMPDIR=str(out), DOTNET_CLI_HOME=str(out))
if not args.reuse:
    prepare()
if args.build_only:
    raise SystemExit()

# Keep rc files, outputs, HOME and SDK scratch space isolated. Don't inherit LEDGER_* or profiler settings.
env = {k: os.environ[k] for k in ("PATH", "DOTNET_ROOT", "DOTNET_PROCESSOR_COUNT") if k in os.environ}
env.update(HOME=str(out), TMPDIR=str(out), XDG_DATA_HOME=str(out), DOTNET_CLI_HOME=str(out),
           LANG="C.UTF-8", TZ="UTC", COLUMNS="120", DOTNET_CLI_TELEMETRY_OPTOUT="1")
journal = out / "entries.dat"

def corpus(n):
    shops = [("Office", "Stationery"), ("Travel", "Rail"), ("Meals", "Cafe"), ("Utilities", "Phone")]
    with journal.open("w", encoding="utf-8") as f:
        for i in range(n):
            account, payee = shops[i % len(shops)]
            f.write(f"2025/03/{1+i*28//n:02} * {payee} {i+1}\n"
                    f"    Expenses:{account}  {1+i%90}.{i*7%100:02} USD\n    Assets:Bank:Checking\n\n")

def invoke(mode, task, report=False):
    stdout, stderr = out / f"{mode}.out", out / f"{mode}.err"
    binary = out / ("plain" if mode=="placebo" else mode) / cli / "bin/Release/net10.0/NLedger-cli.dll"
    limit = ["--head", str(args.head)] if task == "register" and args.head else []
    flags = {"IMMUTIVE_OPTIMIZE_REPORT":"1"} if report else {}
    with stdout.open("wb") as so, stderr.open("wb") as se:
        start = time.perf_counter()
        with subprocess.Popen(["dotnet", binary, "-f", journal.name, *limit, task], cwd=out, env={**env, **flags},
                              stdin=subprocess.DEVNULL, stdout=so, stderr=se) as process:
            _, status, usage = os.wait4(process.pid, 0)
            elapsed = (time.perf_counter() - start) * 1000
            process.returncode = os.waitstatus_to_exitcode(status)
    err = stderr.read_text().splitlines()
    if process.returncode or any(not report or not s.startswith("IMOPT") for s in err):
        raise RuntimeError(f"{mode} {task} exit={process.returncode}: {err[:12]}")
    if report:
        print(*err, sep="\n")
    output = stdout.read_bytes()
    if not output.strip():
        raise RuntimeError("Report is empty")
    if task == "register" and output.count(b"\n") != 2 * min(n, args.head or n):
        raise RuntimeError("Unexpected register size")
    return sha(output), round(elapsed, 2), round(usage.ru_maxrss/1024, 2), round(1000*(usage.ru_utime+usage.ru_stime), 2)

for n in args.sizes:
    corpus(n)
    for task in args.tasks:
        print(f"start {task} n={n}" + (f" --head {args.head}" if task == "register" and args.head else ""), flush=True)
        timings = {m: [] for m in modes}
        expected = None
        with ThreadPoolExecutor(max_workers=2 if args.paired else 1) as pool:
            for i in range(args.rounds):
                order = modes[::1 if i % 2 == 0 else -1]
                runs = [pool.submit(invoke, mode, task) for mode in order]
                for mode, job in zip(order, runs):
                    digest, ms, rss, cpu = job.result()
                    expected = expected or digest
                    if digest != expected:
                        raise RuntimeError(f"{task} {mode} output differs, round {i+1}")
                    timings[mode].append((ms, rss, cpu))
        stdout = out / "plain.out"
        print(f"{task} {n} stdout={stdout.stat().st_size}B sha256={expected}", flush=True)
        for mode, pairs in timings.items():
            ms, rss, cpu = map(statistics.median, zip(*pairs))
            print(f"{mode} CPU={cpu:.2f}ms samples={[x[2] for x in pairs]}")
            pairs = [(m,r) for m,r,_ in pairs]
            print(f"{mode} median={ms:.2f}ms peakRSS={rss:.2f}MiB pairs(ms,MiB)={pairs}", flush=True)
        if "package" in modes and invoke("package", task, True)[0] != expected:
            raise RuntimeError("Diagnostic run changed output")
