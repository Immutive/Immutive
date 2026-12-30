"""Run with two trusted source trees and an empty temporary output directory."""
from pathlib import Path
from subprocess import run, PIPE, STDOUT
from time import perf_counter
import os
import shutil
import sys

old, new, out = map(lambda p: Path(p).resolve(), sys.argv[1:])
here = Path(__file__).resolve().parent
out.mkdir()
tools = old / 'products/StructuralView/src/Immutive.Invariants/tools'
probe = out / 'probe.targets'
probe.write_text(f"""<Project>
<ItemGroup Condition="'$(MSBuildProjectName)' == 'ConfigurationEditor'">
  <Compile Remove="Program.cs" />
  <Compile Include="{here / 'Probe.cs'}" />
</ItemGroup>
</Project>""")


def command(root, *args, expected=0, capture=False):
    env = os.environ.copy()
    env.pop('IMMUTIVE_INPUTS', None)
    if capture:
        env['IMMUTIVE_INPUTS'] = str(out / 'inputs')
    start = perf_counter()
    proc = run(['dotnet', *map(str, args)], env=env, cwd=root, stdout=PIPE, stderr=STDOUT, text=True)
    print(f'{args[0] if isinstance(args[0], str) else args[0].name} {perf_counter()-start:.2f}s exit={proc.returncode}')
    if proc.returncode != expected:
        raise RuntimeError(proc.stdout)
    if args[0] != 'build':
        print(proc.stdout.strip())
    return proc.stdout


def build(root, tag, *extra):
    dest = out / tag
    command(root, 'build', 'examples/ConfigurationEditor', '-c', 'Release', '-m:1',
            '--no-restore', '--no-dependencies', '-t:Rebuild', *extra)
    shutil.copytree(root / 'examples/ConfigurationEditor/bin/Release/net10.0', dest)
    return dest / 'ConfigurationEditor.dll'


def plain(root, tag):
    dll = root / 'examples/ConfigurationEditor/bin/Release/net10.0/ConfigurationEditor.dll'
    command(root, dll, '--check')
    shutil.copytree(dll.parent, out / tag)
    return out / tag / dll.name


before, after = plain(old, "before"), plain(new, "after")
instrumented = build(old, 'capture', '-p:CompilerResponseFile=' + str(tools / 'CaptureInvariants.rsp'))
command(old, instrumented, '--check', capture=True)
cli = ['run', '--file', tools / 'CompareInvariants.cs', '--', before, after, 'ConfigurationEditor.Budget']
for mode, expected in [((), 0), (('--inputs', out/'inputs'), 0), (('--inputs', out/'inputs', '--explore'), 2)]:
    log = command(old, *cli, *mode, expected=expected)
    assert ' 0 differences;' in log
    if expected == 2:
        assert 'Sample limit reached.' in log
for root, tag, status in [(old, 'original', 1), (new, 'changed', 0)]:
    app = build(root, tag, '-p:CustomAfterMicrosoftCommonTargets=' + str(probe))
    command(root, app, expected=status)
