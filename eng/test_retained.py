"""The release rehearsal and handover proof must work with both old repositories gone."""
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

if __package__:
    from . import cutover, handover, vc_baseline as baseline
else:
    import cutover
    import handover
    import vc_baseline as baseline


class Retained(unittest.TestCase):
    def test_all_assets_and_both_linux_inputs(self):
        self.assertEqual(len(cutover.assets()), 19)
        with TemporaryDirectory() as tmp:
            for version in ("1.0.0", "1.0.2"):
                folder = Path(tmp) / version
                manifest = baseline.stage(version, folder)
                self.assertEqual(manifest["version"], version)
                self.assertEqual(len(list(folder.iterdir())), 3)
                with self.assertRaises(FileExistsError):
                    baseline.stage(version, folder)

    def test_asset_loss_substitution_and_injection(self):
        with TemporaryDirectory() as tmp:
            for mode in ("lost", "changed", "extra"):
                name = Path(tmp) / (mode + ".zip")
                with ZipFile(name, "w") as out:
                    data = cutover.assets()
                    if mode == "extra":
                        data["../unexpected"] = b"extra"
                    elif mode == "lost":
                        data.popitem()
                    else:
                        data[next(iter(data))] = b"replacement"
                    for path, content in data.items():
                        out.writestr(path, content)
                with self.subTest(mode=mode), self.assertRaises(ValueError):
                    cutover.assets(name)

    def test_owner_list_is_exclusive_and_required(self):
        owner = '<li><a class="username" href="/profiles/Immutive">Immutive</a></li>'
        html = '<ul class="list-unstyled owner-list">' + owner + '</ul>'
        baseline.owner(html)
        for altered in (owner, html.replace("Immutive", "Other"),
                        html.replace('</ul>', owner.replace("Immutive", "Other") + '</ul>')):
            with self.assertRaises(ValueError):
                baseline.owner(altered)

    def test_handover_evidence_cannot_silently_disappear(self):
        records = handover.records()
        handover.audit_records(records)
        for repo, path in (("StructuralView", "issues/16"), ("ValueCollections", "issues/7"),
                           ("StructuralView", "pulls/270")):
            old = records[repo].pop(path)
            with self.subTest(path=path), self.assertRaises(ValueError):
                handover.audit_records(records)
            records[repo][path] = old
