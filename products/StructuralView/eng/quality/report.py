"""Use the monorepo's v1 engine for both the product CLI and Python imports."""
from pathlib import Path
from runpy import run_path

# Resolve schema.json next to the shared implementation, regardless of the caller's cwd.
_shared = Path(__file__).resolve().parents[4] / "assurance/v1/report.py"
globals().update(run_path(str(_shared), run_name=__name__))
