"""実装の計時を行わず、集計と除外条件を固定した記録で検査する。"""
from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from matrix import BASE, Sample, cases, features, parse
from report import metrics, ORDERS, read_runs, summarize


def log(reverse=False):
    lines = ["runtime\t10.0.16\tX64\t2"]
    lines.extend(f"feature\t{test}\t{method}\t1 件" for test, method in features())
    for op, size, pattern, method in list(cases())[::(-1 if reverse else 1)]:
        result = "budget" if method == "aqua-graphcompare" and size > 128 else "ok\t4\t0.25\t0"
        lines.append(f"case\t{op}\t{size}\t{pattern}\t{method}\t{result}")
    return "\n".join(lines)


class Checks(unittest.TestCase):
    def test_coverage_and_rejections(self):
        valid = log()
        _, rows, observations = parse(valid, "net10.0")
        self.assertEqual(72, len(observations))
        self.assertEqual(414, len(rows))
        self.assertEqual(384, sum(row.status == "ok" for row in rows.values()))
        for damaged in (valid.rsplit("\n", 1)[0], valid + "\n" + valid.splitlines()[-1],
                        valid.replace("feature", "unknown", 1),
                        valid.replace("0.25", "nan", 1), valid.replace("0.25", "-1", 1),
                        valid.replace("budget", "ok\t1\t10\t0", 1),
                        valid.replace(f"{BASE}\tok\t4\t0.25\t0", f"{BASE}\tincompatible", 1)):
            with self.assertRaises(ValueError):
                parse(damaged, "net10.0")
        with self.assertRaises(ValueError):
            parse(valid, "net11.0")

    def test_medians_ratios_and_zero_denominator(self):
        a = summarize([Sample("ok", 2, us, us * 2) for us in (4, 1, 2, 100)])
        self.assertEqual((3, 1, 100, 6), a[1:])
        self.assertEqual("1.500000", metrics(a, a._replace(us=2))[3])
        self.assertEqual("NA", metrics(a, a._replace(allocated=0))[-1])
        self.assertEqual(("NA",) * 6, metrics(summarize([Sample("incompatible")]), a))
        with self.assertRaises(ValueError):
            summarize([Sample("incompatible"), Sample("ok", 1, 1, 1)])

    def test_order_and_hashes(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "raw").mkdir()
            info = {"logs": {}}
            for i, order in enumerate(ORDERS, 1):
                name = f"net10.0-{i}.tsv"
                data = log(order == "reverse").encode()
                (root / "raw" / name).write_bytes(data)
                info["logs"][name] = sha256(data).hexdigest()
            read_runs(root, info, "net10.0")
            wrong = log().encode()
            (root / "raw" / name).write_bytes(wrong)
            with self.assertRaisesRegex(ValueError, "記録"):
                read_runs(root, info, "net10.0")
            info["logs"][name] = sha256(wrong).hexdigest()
            with self.assertRaisesRegex(ValueError, "実行順"):
                read_runs(root, info, "net10.0")
