import unittest
from unittest.mock import patch
import json

if __package__:
    from . import route
    from .integration_inputs import diff, affected, outputs, reusable, ALL, SV, INV, VC, IMM, PURITY, GUIDES
else:
    import route
    from integration_inputs import diff, affected, outputs, reusable, ALL, SV, INV, VC, IMM, PURITY, GUIDES


class Integration(unittest.TestCase):
    def test_development_docs_do_not_hide_other_site_inputs(self):
        docs = ["M", "policy/development.md", "M", ".agents/skills/immutive-development/SKILL.md",
                "M", "docs/cycle.md"]
        self.assertEqual(affected(docs), set())
        self.assertEqual(affected(docs + ["D", "products/ValueCollections/docs/intro.md"]), {VC})
        for path in ("policy/new.md", ".agents/skills/other/SKILL.md", "portal/site.py"):
            self.assertEqual(affected(docs + ["A", path]), ALL, path)
        self.assertEqual(affected(["T", "policy/development.md"]), ALL)

    def test_offline_readers_are_not_site_inputs(self):
        for name in ("vc_evidence", "vc_coverage", "test_vc_evidence", "test_vc_hashes",
                     "report_links", "test_report_links"):
            reader = f"eng/{name}.py"
            self.assertEqual(affected(["M", reader, "A", "docs/quality.md"]), set())
            self.assertEqual(affected(["D", reader]), ALL)
            self.assertEqual(affected(["T", reader]), ALL)
            self.assertEqual(affected(["D", "products/ValueCollections/src/X.cs", "A", reader]), {VC})
            for other in ("eng/vc_hashes.py", "eng/vc_evidence_old.py", "portal/site.py", "eng/route.py",
                          "eng/release_route.py", "eng/release_handoff.py", "portal/quality_archive.py"):
                self.assertEqual(affected(["M", reader, "M", other]), ALL, other)

    def test_rehearsal_links_alone_do_not_build_the_site(self):
        self.assertEqual(affected(["M", "docs/release-route.md", "A", "eng/report_links.py",
                                   "A", "eng/test_report_links.py"]), set())

    def test_research_does_not_publish_or_disable_product_checks(self):
        for name in ("contract-analysis", "interning", "ownership", "semantic-collections",
                     "validated-updates", "value-sequences"):
            path = f"docs/experiments/{name}/Program.cs"
            self.assertEqual(affected(["M", path]), set())
            self.assertEqual(set(route.select([path], route.check_manifest())["direct"]),
                             set(route.CHECK_PRODUCTS))
            self.assertEqual(affected(["D", "products/StructuralView/examples/A.cs", "A", path]), {SV})
            self.assertEqual(affected(["D", path, "A", "products/ValueCollections/docs/a.md"]), {VC})
        for path in ("docs/experiments/new/Program.cs", "docs/experiments/ownership-copy/x.md",
                     "docs/experiments/ownership/../x", "docs/experiments/ownership/a\\b",
                     "examples/ConfigurationEditor/App.razor", "examples/BusinessDataManagement/Store.cs",
                     "examples/FactorySimulator/Browser/FactorySimulator.Browser.csproj",
                     "portal/site.py", "design/tokens.css"):
            self.assertEqual(affected(["M", "docs/experiments/ownership/a.cs", "A", path]), ALL, path)
        self.assertEqual(affected(["T", "docs/experiments/ownership/a.cs"]), ALL)

    def test_pages_handoff(self):
        import os
        from pathlib import Path
        import subprocess
        import tempfile
        import textwrap
        import shutil
        if not shutil.which("jq") or os.name != "posix":
            self.skipTest("Pages runs on Linux with jq")
        workflow = (Path(__file__).resolve().parents[1] / ".github/workflows/pages-route.yml").read_text()
        script = textwrap.dedent(workflow.split("- &freshness", 1)[1].split("run: |", 1)[1].split("\n      - ", 1)[0])
        self.assertEqual(workflow.count("- *freshness"), 2)
        old, tip = "a"*64, "b"*64
        repo = "Immutive/Immutive"
        run = dict(path=".github/workflows/integration.yml", head_sha=tip, head_branch="main",
                   event="push", head_repository=dict(full_name=repo), status="queued", conclusion=None, id=123)
        stub = """
gh() {
  case "$2" in
    */git/ref/heads/main) echo "$TIP" ;;
    */compare/*) echo "$COMPARE" ;;
    */actions/runs*) echo "$RUNS" ;;
    *) return 1 ;;
  esac
}
sleep() { :; }
"""
        with tempfile.TemporaryDirectory() as temp:
            output, summary = Path(temp)/"out", Path(temp)/"summary"
            def check(job, target=tip, relation="ahead", runs=None, event="push", expected=None):
                output.write_text("")
                summary.write_text("")
                env = dict(os.environ, GITHUB_SHA=old, GITHUB_JOB=job, GITHUB_REPOSITORY=repo,
                           GITHUB_EVENT_NAME=event, GITHUB_SERVER_URL="https://github.com",
                           GITHUB_OUTPUT=str(output), GITHUB_STEP_SUMMARY=str(summary), TIP=target,
                           ADVANCED="true" if job == "store" else "", WAIT_MOVED="",
                           COMPARE=json.dumps(dict(status=relation, merge_base_commit=dict(sha=old))),
                           RUNS=json.dumps(dict(workflow_runs=[run] if runs is None else runs)))
                result = subprocess.run(["bash", "-c", stub + script], env=env, capture_output=True)
                self.assertEqual(result.returncode == 0, expected is not None, result.stderr)
                self.assertEqual(output.read_text().strip(), expected or "")
                self.assertEqual("runs/123" in summary.read_text(), expected == "current=false")
            check("gate", target=old, expected="current=true")
            for job in ("gate", "deploy", "store"):
                check(job, expected="current=false")
                check(job, relation="diverged")
                check(job, runs=[])
                check(job, runs=[dict(run, status="completed", conclusion="failure")])
                check(job, target="")
                check(job, event="workflow_dispatch")
            check("store", target=old)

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
        self.assertEqual(affected(["M", "products/RollingStatistics/README.md"]), {GUIDES})
        self.assertEqual(affected(["M", "products/ValueCollections/eng/test_release.py"]), set())
        self.assertEqual(affected(["M", "checks/Immutability/consumer.py"]), set())
        for path in ("src/PurityAnalyzer.cs", "README.ja.md", "API.md", "Guide.ja.md", "examples/FirstCheck/Program.cs"):
            self.assertEqual(affected(["M", "products/Purity/" + path]), {PURITY})
        self.assertEqual(affected(["M", "products/Optimize/README.md"]), {GUIDES})
        self.assertEqual(affected(["A", "products/SemanticCollections/src/Immutive.SemanticCollections/SortedSequence.cs"]), set())
        self.assertEqual(affected(["A", "products/Interning/src/Immutive.Interning/InterningContext.cs"]), set())
        self.assertEqual(affected(["A", "products/Memoization/src/Immutive.Memoization/Memoize.cs"]), set())
        self.assertEqual(affected(["A", "products/StateMachines/README.md"]), ALL)
        self.assertEqual(affected(["D", "products/StateMachines/eng/ci.py", "M", "products/Invariants/README.md"]), {INV})
        self.assertEqual(affected(["D", "products/Optimize/eng/ci.py", "A", "products/Invariants/README.md"]), {INV})
        self.assertEqual(affected(["D", "products/Purity/eng/ci.py", "A", "products/Invariants/README.md"]), {INV})
        self.assertEqual(affected(["M", "products/StructuralView/src/Inputs/X.cs"]), {SV, INV})
        self.assertEqual(affected(["M", "products/StructuralView/src/StructuralView/X.cs"]), {SV})
        self.assertEqual(affected(["M", "products/Unknown/src/X.cs"]), ALL)
        self.assertEqual(affected(["M", "products/Immutability/../X.cs"]), ALL)

    def test_new_and_updated_guides_always_rebuild_the_portal(self):
        for status in ("A", "D"):
            self.assertEqual(affected([status, "products/NewProduct/README.md"]), ALL)
        for path in ("SemanticCollections/README.ja.md", "Interning/README.md", "Memoization/README.ja.md",
                     "StateMachines/API.md", "StateMachines/PERFORMANCE.ja.md", "NewProduct/Guide.md"):
            self.assertEqual(affected(["M", "products/" + path]), {GUIDES})
        with patch.dict(outputs.__globals__, previous=lambda: ("a"*64, "b"*64),
                        diff=lambda *_: {GUIDES}, reusable=lambda *_: ALL):
            plan = outputs("push", "b"*64, "c"*64)
            self.assertTrue(plan["site"])
            self.assertFalse(plan["sv"])
            self.assertEqual(set(plan["reuse"].split()), ALL)

    def test_workflow_lab_and_its_inputs_rebuild_browser_apps(self):
        for path in ("examples/WorkflowLab/Browser/App.razor", "examples/WorkflowLab/Checks/Program.cs",
                     "products/StateMachines/Directory.Build.props", "products/StateMachines/src/Rule.cs",
                     "products/StateMachines/samples/Workflows/Device.cs"):
            for status in ("A", "M", "D"):
                self.assertEqual(affected([status, path]), ALL, (status, path))
        for path in ("tests/Contracts/Program.cs", "benchmarks/Benchmarks.csproj", "verify.py"):
            self.assertFalse(affected(["M", "products/StateMachines/" + path]))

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
            self.assertEqual(set(push["reuse"].split()), {IMM, INV, PURITY})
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
