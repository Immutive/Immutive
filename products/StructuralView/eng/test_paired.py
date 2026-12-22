import unittest

from paired.run import BUILTIN, read, review


class PairedTests(unittest.TestCase):
    def test_missing_duplicate_and_wrong_results_fail(self):
        lines = [f"32\t{pattern}\t{method}\t{operation}\t0\t1.0\t48"
                 for pattern in ("none", "first", "last", "sparse", "all")
                 for method in BUILTIN for operation in ("count", "first")]
        data = read("\n".join(lines), [32])
        self.assertEqual(30, len(list(review([data, data]))))
        with self.assertRaises(RuntimeError):
            read("\n".join(lines[:-1]), [32])
        with self.assertRaises(ValueError):
            read("\n".join(lines + lines[:1]), [32])
        modified = dict(data)
        modified[next(iter(data))] = (1, 1.0, 48)
        with self.assertRaises(ValueError):
            list(review([data, modified]))
        with self.assertRaises(ValueError):
            list(review([data]))
