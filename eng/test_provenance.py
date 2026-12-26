"""Negative checks for the policy contract using local fixtures."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

if __package__:
    from . import provenance as p
else:
    import provenance as p


class Policy(unittest.TestCase):
    def setUp(self):
        self.data = p.manifest()
        directory = TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        files = ["policy/development.md", "docs/quality.md", ".agents/skills/immutive-development/SKILL.md"]
        files += ["assurance/v1/" + f for f in p.QUALITY | {"origin.json"}]
        for prefix in ["", *("products/" + name + "/" for name in p.SOURCES)]:
            files += [prefix + f for f in ("AGENTS.md", ".github/pull_request_template.md")]
            if prefix:
                files += [prefix + "eng/quality/" + f for f in ("report.py", "test_report.py")]
        for file in files:
            target = self.root / file
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(p.read(p.ROOT / file).replace(b"\n", b"\r\n"))

    def test_quality_policy_must_remain_available_to_the_site(self):
        (self.root / "docs/quality.md").rename(self.root / "docs/moved.md")
        with self.assertRaisesRegex(ValueError, "quality.md"):
            p.policy(self.data, self.root)

    def test_next_edition_needs_no_external_pin_or_code_change(self):
        document = self.root / "policy/development.md"
        original = document.read_bytes()
        version = p.policy(self.data, self.root)["edition"]
        marker = f"第{version}版".encode()
        document.write_bytes(original.replace(marker, f"第{version + 1}版".encode(), 1))
        self.assertEqual(p.policy(self.data, self.root)["edition"], version + 1)
        document.write_bytes(original.replace(marker, "第7版".encode(), 1))
        with self.assertRaisesRegex(ValueError, "edition"):
            p.policy(self.data, self.root)

    def test_stale_product_copy_or_missing_bridge(self):
        folder = self.root / "products/ValueCollections/eng/quality"
        stale = folder / "schema.json"
        stale.write_text("{}")
        with self.assertRaisesRegex(ValueError, "shared copy"):
            p.policy(self.data, self.root)
        stale.unlink()
        (folder / "report.py").write_text("pass")
        with self.assertRaisesRegex(ValueError, "entry point"):
            p.policy(self.data, self.root)

    def test_stale_product_skill(self):
        path = self.root / "products/StructuralView/.agents/skills/immutive-development/SKILL.md"
        path.parent.mkdir(parents=True)
        path.write_text("old")
        with self.assertRaisesRegex(ValueError, "shared copy"):
            p.policy(self.data, self.root)

    def test_policy_and_product_edits(self):
        product = self.root / "products/StructuralView"
        with (product / "AGENTS.md").open("a") as stream:
            stream.write("\nLocal product guidance\n")
        self.assertEqual(p.policy(self.data, self.root)["files"], 4)
        template = product / ".github/pull_request_template.md"
        template.write_bytes(template.read_bytes().replace(b"Immutive/Immutive/blob/main/", b"Immutive/.github/blob/main/"))
        with self.assertRaisesRegex(ValueError, "policy link"):
            p.policy(self.data, self.root)

    def test_root_policy_must_match(self):
        (self.root / "AGENTS.md").write_text("No policy")
        with self.assertRaisesRegex(ValueError, "policy link"):
            p.policy(self.data, self.root)

    def test_quality_changes_even_when_origin_updated(self):
        folder = self.root / "assurance/v1"
        report = folder / "report.py"
        report.write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "shared file"):
            p.policy(self.data, self.root)
        origin = folder / "origin.json"
        record = json.loads(origin.read_bytes())
        record["files"]["report.py"] = p.sha256(report.read_bytes()).hexdigest()
        origin.write_text(json.dumps(record))
        with self.assertRaisesRegex(ValueError, "origin"):
            p.policy(self.data, self.root)


if __name__ == "__main__":
    unittest.main()
