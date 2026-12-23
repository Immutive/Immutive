"""Keep the shared report and provenance tests in product-level discovery."""
from pathlib import Path
from runpy import run_path
import sys
import unittest
from unittest.mock import patch

_here = Path(__file__).resolve()
_shared = _here.parents[4] / "assurance/v1"
# The original suite imports 'report' by name. Exercise the product adapter.
with patch.object(sys, "path", [str(_here.parent), *sys.path]):
    QualityTests = run_path(str(_shared / "test_report.py"))["QualityTests"]
QualityOriginTests = run_path(str(_shared / "test_origin.py"))["QualityOriginTests"]

if __name__ == "__main__":
    unittest.main()
