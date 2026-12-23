"""HTTP probes use fixtures here. Only portal/live.py itself performs requests."""
from contextlib import redirect_stdout
import io
import unittest

import live


def fixture(url):
    if url in {live.ROOT, live.ROOT + "Immutive/"}:
        return 404, ""
    path = url.removeprefix(live.PROJECT_SV)
    if path.startswith("next/"):
        language = "ja" if path.startswith("next/ja/") else "en"
        return 200, f'<html lang="{language}"><h1>Title</h1>'
    return 200, f'<a href="/Immutive/StructuralView/next/{path.replace("docs/", "concepts/")}">Open</a>'


class Live(unittest.TestCase):
    def run_probe(self, override=None):
        requested = []
        def fetch(url):
            requested.append(url)
            if override and url == live.PROJECT_SV + "ja/docs/":
                return override
            return fixture(url)
        with redirect_stdout(io.StringIO()) as out:
            status = live.check(fetch)
        return status, out.getvalue(), requested

    def test_project_only_without_old_site(self):
        status, text, requests = self.run_probe()
        self.assertEqual(status, 0)
        self.assertEqual(text.count("not published"), 2)
        self.assertEqual(text.count("PASS 200"), 8)
        self.assertEqual(len(requests), 18)
        self.assertFalse(any(url.startswith(live.ROOT + "StructuralView/") for url in requests))

    def test_reject_alias_failure_and_unexpected_redirect(self):
        for bad in [(404, ""), (200, '<a href="/StructuralView/next/ja/concepts/">old project</a>'), (200, '<a href="https://example.org/">go</a>'),
                    (200, '<a href="/Immutive/StructuralView/next/concepts/">wrong language</a>')]:
            with self.subTest(bad=bad):
                status, text, requests = self.run_probe(bad)
                self.assertEqual(status, 1)
                self.assertNotIn("https://example.org/", requests)
                self.assertIn("FAIL " + live.PROJECT_SV + "ja/docs/", text)
