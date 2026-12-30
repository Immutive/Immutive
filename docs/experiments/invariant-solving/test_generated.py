"""Compile the interval methods once and compare with direct finite enumeration."""
import operator
from pathlib import Path
import random
import subprocess
import tempfile
import unittest

from derive import emit
from test_derive import model


COMPARE = dict(Equals=operator.eq, NotEquals=operator.ne, LessThan=operator.lt,
               LessThanOrEqual=operator.le, GreaterThan=operator.gt, GreaterThanOrEqual=operator.ge)
OPS = dict(COMPARE, Add=operator.add, Subtract=operator.sub,
           ConditionalAnd=operator.and_, ConditionalOr=operator.or_)


def expressions():
    pick = random.Random(455).choice

    def term():
        return [pick(("Add", "Subtract")), pick("XY"), pick(("X", "Y", -3, -1, 0, 1, 2))]

    def comparison():
        return [pick(tuple(COMPARE)), term(), term()]

    # Force signed rounding in both directions, even if random branches mask it.
    yield ["LessThan", ["Add", "X", "X"], "Y"]
    yield ["Equals", ["Subtract", 1, "X"], ["Add", "Y", "Y"]]
    for _ in range(48):
        yield ["ConditionalOr", comparison(), ["ConditionalAnd", comparison(), comparison()]]


def evaluate(expr, env):
    if not isinstance(expr, list):
        return env.get(expr, expr)
    op, left, right = expr
    return OPS[op](evaluate(left, env), evaluate(right, env))


def compile_and_run(methods, calls):
    obj = Path(__file__).resolve().parent / "obj"
    obj.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=obj) as folder:
        Path(folder, "Compare.csproj").write_text("""
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>
</Project>""")
        source = ["static class Compare {", *methods, "static void Main() {", *calls, "}}"]
        Path(folder, "Compare.cs").write_text("\n".join(source))
        subprocess.run(["dotnet", "build", "--disable-build-servers", "-m:1", "-p:NuGetAudit=false",
                        "-c", "Release", "-v:q"], cwd=folder, check=True)
        return subprocess.check_output(["dotnet", "bin/Release/net11.0/Compare.dll"],
                                       cwd=folder, text=True).splitlines()


class Generated(unittest.TestCase):
    def test_signed_intervals(self):
        methods, calls, cases = [], [], []
        for expr in expressions():
            fixture = model(expr)
            for output, given in (("X", "Y"), ("Y", "X")):
                for choose in (min, max):
                    name = f"Pick{len(methods)}"
                    methods.append(emit(fixture, output, choose.__name__, name))
                    calls.append(f'for (int i = -5; i <= 5; i++) System.Console.WriteLine({name}(i));')
                    for i in range(-5, 6):  # Include one input beyond each endpoint.
                        matches = [j for j in range(-4, 5)
                                   if all(evaluate(rule, {output: j, given: i})
                                          for rule in fixture["rules"].values())]
                        cases.append((choose(matches, default=None), expr, output, choose.__name__, i))
        results = compile_and_run(methods, calls)
        self.assertEqual(len(cases), len(results))
        for (expected, *details), actual in zip(cases, results):
            self.assertEqual(expected, int(actual) if actual else None, details)
