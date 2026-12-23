"""製品の RC 保持と中断後の再開を、版一覧の例で確認する。"""
from copy import deepcopy
import unittest

if __package__:
    from .rc_retention import GROUPS, plan, resume
else:
    from rc_retention import GROUPS, plan, resume


def listing(product="structuralview", count=12):
    return {package: [
        {"id": i * 100 + n, "name": f"1.0.0-rc.{n}",
         "created_at": f"2026-12-{n:02d}T00:00:0{i}Z"}
        for n in range(1, count + 1)] for i, package in enumerate(GROUPS[product])}


class RetentionTests(unittest.TestCase):
    def test_current_product_inventory(self):
        self.assertEqual(set(GROUPS), {'structuralview', 'invariants', 'valuecollections', 'immutability'})
        self.assertEqual(sum(map(len, GROUPS.values())), 9)

    def test_product_scope_and_order(self):
        for product, packages in GROUPS.items():
            with self.subTest(product=product):
                for n in (0, 9, 10):
                    self.assertEqual(plan(product, listing(product, n)), [])
                rows = listing(product)
                for versions in rows.values():
                    versions.reverse()
                self.assertEqual(plan(product, rows), [
                    (p, packages.index(p) * 100 + n, f"1.0.0-rc.{n}")
                    for n in (1, 2) for p in reversed(packages)])

    def test_generation_uses_last_creation_across_packages(self):
        product = "structuralview"
        rows = listing(count=11)
        rows[GROUPS[product][-1]][0]["created_at"] = "2026-12-31T00:00:00Z"
        result = plan(product, rows, "1.0.0-rc.1")
        self.assertEqual(len(result), 6)
        self.assertEqual({t[2] for t in result}, {"1.0.0-rc.2"})

    def test_only_canonical_lowercase_rc_with_positive_number(self):
        rows = listing("invariants", 11)
        versions = rows["Immutive.Invariants"]
        names = ["0.4.0-rc.1", "1.0.0", "1.0.0-beta.1", "1.0.0-RC.14", "1.0.0-rc.00",
                 "01.0.0-rc.1", "1.00.0-rc.1", "1.0.00-rc.1", "1.0.0-rc.02",
                 "1.0.0-rc.0", "1.0.0-rc.1+sha", "1.0.0-rc.1.2", "1.0.0-rc.1\n",
                 "1.0.0-rc.１", "v1.0.0-rc.1", "1.0.0-rc.-1"]
        for index, name in enumerate(names, start=50):
            versions.append({"id": index, "name": name, "created_at": "2026-01-01T00:00:00Z"})
        self.assertEqual(plan("invariants", rows), [("Immutive.Invariants", 1, "1.0.0-rc.1")])

    def test_protected_must_be_in_held_generations(self):
        rows = listing("valuecollections")
        self.assertEqual(len(plan("valuecollections", rows, "1.0.0-rc.3")), 2)
        for name in ("1.0.0-rc.2", "1.0.0-rc.13", "", "1.0.0"):
            with self.subTest(name=name), self.assertRaises(ValueError):
                plan("valuecollections", rows, name)

    def test_reject_ambiguous_boundary(self):
        rows = listing("invariants")
        versions = rows["Immutive.Invariants"]
        versions[2]["created_at"] = versions[1]["created_at"]
        with self.assertRaises(ValueError):
            plan("invariants", rows)

    def test_incomplete_or_foreign_package(self):
        for product, rows in [("other", {}), ("invariants", {}), ("invariants", listing()),
                              ("invariants", {**listing("invariants"), "other": []})]:
            with self.subTest(product=product), self.assertRaises(ValueError):
                plan(product, rows)
        rows = listing()
        rows[GROUPS["structuralview"][0]].pop(0)
        with self.assertRaises(ValueError):
            plan("structuralview", rows)

    def test_invalid_or_duplicate_records(self):
        for change in ({"id": 0}, {"id": True}, {"id": 2}, {"name": "1.0.0-RC.2"},
                       {"created_at": "2026-13-01T00:00:00Z"}, {"created_at": "2026-01-01"},
                       {"name": None}, {"id": "1"}, {"created_at": None}):
            rows = listing("invariants")
            rows["Immutive.Invariants"][0].update(change)
            with self.subTest(change=change), self.assertRaises(ValueError):
                plan("invariants", rows)

    def test_resume_only_approved_removals(self):
        product, protected = "structuralview", "1.0.0-rc.12"
        approved = listing()
        current = deepcopy(approved)
        requested = plan(product, approved, protected)
        for i, (package, version_id, _) in enumerate(requested):
            current[package] = [r for r in current[package] if r["id"] != version_id]
            self.assertEqual(resume(product, approved, current, protected), requested[i + 1:])
        self.assertEqual(approved, listing())

    def test_resume_rejects_other_changes(self):
        approved = listing("invariants")
        approved["Immutive.Invariants"].append(
            {"id": 25, "name": "1.0.0", "created_at": "2026-01-01T00:00:00Z"})
        for mutation in (lambda v: v.pop(), lambda v: v.pop(2),
                         lambda v: v[0].update(id=122),
                         lambda v: v[1].update(created_at="2026-10-01T00:00:00Z"),
                         lambda v: v[1].update(name="1.1.0-rc.7"),
                         lambda v: v.append(dict(v[1], id=120, name="2.0.0"))):
            current = deepcopy(approved)
            mutation(current["Immutive.Invariants"])
            with self.assertRaises(ValueError):
                resume("invariants", approved, current)


if __name__ == "__main__":
    unittest.main()
