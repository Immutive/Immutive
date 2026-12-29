"""Compare CoreCLR's diffable listings, retaining opcodes, operands and branch targets."""
from hashlib import sha256
from pathlib import Path
import re
import tempfile

from verify import APP, BUILD, ROOT, run


def compare(work):
    output = work / "listings.txt"
    run(work, "dotnet", APP, extra={
        "DOTNET_TieredCompilation": "0",
        "DOTNET_JitDisasm": "Hand:Save* Workflow:Save* *<SaveAsync>*:MoveNext",
        "DOTNET_JitDisasmDiffable": "1",
        "DOTNET_JitStdOutFile": str(output),
    })
    chunks = output.read_text().split("; Assembly listing for method ")[1:]
    if len(chunks) != 6:
        raise ValueError(f"expected exactly six JIT listings, got {len(chunks)}")
    for method in (r":Save\(", r":SaveAsync\(", r"\+<SaveAsync>d__\d+:MoveNext\("):
        normalized = []
        for owner in ("Hand", "Workflow"):
            part, = [s.strip() for s in chunks if re.match(owner + method, s)]
            text = re.sub(r"\b" + owner + r"\b", "Owner", part)
            normalized.append(text)
            size = re.search(r"Total bytes of code (\d+)", part)[1]
            digest = sha256(text.encode()).hexdigest()
            print(f"{part.splitlines()[0]}\n  bytes={size} normalized_sha256={digest}")
        print(f"  same diffable listing: {normalized[0] == normalized[1]}")


if __name__ == "__main__":
    import shutil
    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        for project in ("Generator", "Demo"):
            shutil.copytree(ROOT / project, work / project, ignore=shutil.ignore_patterns("bin", "obj"))
        shutil.copy(ROOT / "NuGet.Config", work)
        run(work, *BUILD)
        compare(work)
