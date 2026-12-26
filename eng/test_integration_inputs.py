import unittest
from unittest.mock import patch
import json

if __package__:
    from . import route
    from .integration_inputs import diff, affected, outputs, reusable, ALL, SV, INV, VC, IMM
else:
    import route
    from integration_inputs import diff, affected, outputs, reusable, ALL, SV, INV, VC, IMM


class Integration(unittest.TestCase):
    def test_research_does_not_publish_or_disable_product_checks(self):
        for name in ("contract-analysis", "interning", "ownership", "semantic-collections", "value-sequences"):
            path = f"docs/experiments/{name}/Program.cs"
            self.assertEqual(affected(["M", path]), set())
            self.assertEqual(set(route.select([path], route.manifest())["direct"]), set(route.PRODUCTS))
            self.assertEqual(affected(["D", "products/StructuralView/examples/A.cs", "A", path]), {SV})
            self.assertEqual(affected(["D", path, "A", "products/ValueCollections/docs/a.md"]), {VC})
        for path in ("docs/experiments/new/Program.cs", "docs/experiments/ownership-copy/x.md",
                     "docs/experiments/ownership/../x", "docs/experiments/ownership/a\\b",
                     "examples/ConfigurationEditor/App.razor", "examples/BusinessDataManagement/Store.cs",
                     "portal/site.py", "design/tokens.css"):
            self.assertEqual(affected(["M", "docs/experiments/ownership/a.cs", "A", path]), ALL, path)
        self.assertEqual(affected(["T", "docs/experiments/ownership/a.cs"]), ALL)

    def test_research_push_catches_up_missing_site_changes(self):
        source, base, head = "a"*64, "b"*64, "c"*64
        def changes(old, new):
            self.assertEqual(new, head)
            paths = ["M", "docs/experiments/contract-analysis/Impact.cs"]
            if old == source:
                paths += ["M", "products/StructuralView/site/build.py"]
            return affected(paths)
        with patch.dict(outputs.__globals__, diff=changes, reusable=lambda *args: ALL):
            with patch.dict(outputs.__globals__, previous=lambda: ("f"*64, base)):
                self.assertFalse(outputs("pull_request", base, head)["site"])
                self.assertFalse(outputs("push", base, head)["site"])
            with patch.dict(outputs.__globals__, previous=lambda: ("f"*64, source)):
                push = outputs("push", base, head)
                self.assertTrue(push["site"] and push["sv"])
                self.assertEqual(set(push["reuse"].split()), ALL - {SV})
            with patch.dict(outputs.__globals__, previous=lambda: ("", None)):
                self.assertTrue(outputs("push", base, head)["sv"])

    def test_large_diff(self):
        docs = ["M", "docs/routing.md"] * 360 + ["A", "README.ja.md", "M", "docs/pages-route.ja.md"]
        self.assertFalse(affected(docs))
        for path in ["products/StructuralView/src/StructuralView/Schema.cs",
                     "products/ValueCollections/Directory.Build.targets",
                     "products/Immutability/README.md", "products/Immutability/README.ja.md", "eng/packages.py",
                     "eng/route.py", "eng/products.json", "portal/site.py", "x/unknown"]:
            self.assertTrue(affected(docs + ["A", path]), path)

    def test_product_scope(self):
        self.assertEqual(affected(["M", "products/ValueCollections/src/X.cs"]), {VC})
        self.assertEqual(affected(["M", "products/Immutability/README.md"]), {IMM})
        self.assertEqual(affected(["M", "products/ValueCollections/eng/test_release.py"]), set())
        self.assertEqual(affected(["M", "checks/Immutability/consumer.py"]), set())
        self.assertEqual(affected(["M", "products/StructuralView/src/Inputs/X.cs"]), {SV, INV})
        self.assertEqual(affected(["M", "products/StructuralView/src/StructuralView/X.cs"]), {SV})
        self.assertEqual(affected(["M", "products/Unknown/src/X.cs"]), ALL)
        self.assertEqual(affected(["M", "products/Immutability/../X.cs"]), ALL)

    def test_deletions_and_moves_follow_the_paths(self):
        removed = ["D", "products/ValueCollections/docs/intro.md"]
        self.assertEqual(affected(removed), {VC})
        self.assertEqual(affected(removed + ["A", "products/Immutability/docs/intro.md"]), {VC, IMM})
        self.assertEqual(affected(removed + ["A", "products/ValueCollections/docs/next.md"]), {VC})
        self.assertEqual(affected(["D", "products/StructuralView/src/Inputs/RuleMessage.cs"]), {SV, INV})
        self.assertEqual(affected(["D", "portal/site.py"]), ALL)

    def test_live_and_history_must_agree(self):
        origin, source, head = "a" * 64, "b" * 64, "c" * 64
        raw = json.dumps(dict(mode="pages", commit=source, nextCommits=dict.fromkeys(ALL, origin)))
        with patch.dict(reusable.__globals__, git=lambda *args: raw, diff=lambda *args: {IMM}), \
                patch("subprocess.run") as run:
            run.return_value.returncode = 0
            self.assertEqual(reusable("d"*64, source, head, lambda: (200, raw)), ALL - {IMM})
            for result in ((404, raw), (200, "{}")):
                self.assertFalse(reusable("d"*64, source, head, lambda: result))
            run.return_value.returncode = 1
            self.assertFalse(reusable("d"*64, source, head, lambda: (200, raw)))

    def test_failed_prior_push_and_explicit_full_runs(self):
        source, base, head = "a"*64, "b"*64, "c"*64
        with patch.dict(outputs.__globals__, previous=lambda: ("f"*64, source),
                        diff=lambda a,b: {VC} if a == base else {SV},
                        reusable=lambda *args: ALL):
            push = outputs("push", base, head)
            self.assertEqual(set(push["reuse"].split()), {IMM, INV})
            self.assertTrue(push["sv"])
            for event in ("workflow_dispatch", "schedule", "workflow_run", "repository_dispatch"):
                plan = outputs(event, base, head)
                self.assertTrue(plan["site"] and plan["sv"])
                self.assertEqual(plan["reuse"], "")

    def test_fallback(self):
        self.assertTrue(diff(None, "a" * 64))
        self.assertTrue(diff("0" * 64, "a" * 64))
        for pairs in [[], ["A"], ["R", "README.md"], ["T", "docs/routing.md"]]:
            self.assertTrue(affected(pairs))


if __name__ == "__main__":
    unittest.main()
