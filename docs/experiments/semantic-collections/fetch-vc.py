"""Stage the pinned GitHub Release as a local feed for this experiment."""
from hashlib import sha256
import json
from pathlib import Path
import sys
from urllib.request import urlopen

root = Path(__file__).resolve().parents[3]
name = "Immutive.ValueCollections.1.0.2.nupkg"
pins = json.loads((root / "eng/cutover.json").read_bytes())
expected = pins["assets"]["ValueCollections"]["v1.0.2"][name]
target = Path(sys.argv[1]) / name
url = "https://github.com/Immutive/Immutive/releases/download/valuecollections/v1.0.2/" + name

if not target.exists():
    with urlopen(url, timeout=60) as response:
        data = response.read(16 * 1024 * 1024)
    if sha256(data).hexdigest() != expected:
        raise SystemExit("Release digest mismatch")
    target.parent.mkdir(parents=True, exist_ok=True)
    with target.open("xb") as stream:
        stream.write(data)
if sha256(target.read_bytes()).hexdigest() != expected:
    raise SystemExit(f"Unexpected file at {target}")
print(expected, target)
