"""Explore one of the reviewed models, using the live Roslyn extraction."""
import argparse
from dataclasses import asdict
import json
import subprocess

import derive
from run import COMMAND
from solve import ambiguity, solve

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("model")
group = parser.add_mutually_exclusive_group()
group.add_argument("--given", nargs="+", metavar="FIELD=INT")
group.add_argument("--emit", metavar="OUTPUT", help="emit a single-output C# method")
group.add_argument("--ambiguity", nargs="+", metavar="INPUT", help="find an input with two outputs")
parser.add_argument("--mode", choices=["any", "all", "min", "max"], default="any")
parser.add_argument("--target", help="objective field for min or max")
parser.add_argument("--limit", type=int, default=100)
args = parser.parse_args()
ir = json.loads(subprocess.check_output([*COMMAND, "extract"], text=True))
if args.model not in ir:
    parser.error(f"choose from {list(ir)}")
model = ir[args.model]
try:
    if args.emit:
        if args.target or args.mode == "all":
            parser.error("choose --mode any/min/max with --emit, without --target")
        print(derive.emit(model, args.emit, args.mode, "Pick"))
    else:
        if args.ambiguity:
            if args.mode != "any" or args.target:
                parser.error("ambiguity compares all valid outputs")
            result = ambiguity(model, args.ambiguity)
        else:
            given = {}
            for assignment in args.given or []:
                key, value = assignment.split("=", 1)
                if key in given:
                    parser.error(f"duplicate input: {key}")
                given[key] = int(value)
            result = solve(model, given, mode=args.mode, target=args.target, limit=args.limit)
        print(json.dumps(asdict(result), indent=2))
except ValueError as error:
    parser.error(str(error))
