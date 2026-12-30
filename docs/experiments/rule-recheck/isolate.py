"""Remove the StructuralView hook in a trial copy, keeping the same generator and runtime."""
from pathlib import Path
import shutil
import sys
stage = Path(sys.argv[1]).resolve()
if not (stage/".trial-536").is_file() or (stage/".git").exists():
    raise ValueError("Use a trial copy")
source = Path((stage/".trial-536").read_text())
relative = Path("products/StructuralView/src/StructuralView.Editing/EditSession.cs")
if "Window? trial" not in (stage/relative).read_text():
    raise ValueError("Missing experiment")
shutil.copyfile(source/relative, stage/relative)
