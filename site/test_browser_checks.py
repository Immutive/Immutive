from io import BytesIO
from unittest import TestCase
from unittest.mock import patch

from browser_checks import check_published, read_site_file
from content import PAGES
from navigation import guides


def response(url, *, revision="current", language=None, canonical=None):
    lang = language or ("ja" if url.startswith(PAGES + "ja/") else "en")
    # Other references to the new commit must not mask a stale search revision.
    # 本文に新しいコミットが書かれていても、ページ自体が古ければ検査を止める。
    html = (f'<html lang="{lang}"><link href="{canonical or url}" rel="canonical">'
            f'<dialog data-revision="{revision}" id="search"></dialog><p>current</p></html>')
    item = BytesIO(html.encode())
    item.url, item.status = url, 200
    return item


class DeploymentTests(TestCase):
    def test_archives_use_the_same_checked_transport_without_text_decoding(self):
        url = PAGES + "assets/SchemaSources.zip"
        content = b"PK\x03\x04\xff\x00"
        item = BytesIO(content)
        item.url, item.status = url, 200
        with patch("browser_checks.urlopen", return_value=item) as fetch:
            self.assertEqual(read_site_file(url), content)
            fetch.assert_called_once_with(url, timeout=30)
        with patch("browser_checks.urlopen", return_value=response(PAGES + "assets/FirstView.zip")):
            with self.assertRaisesRegex(ValueError, "returned 200 at"):
                read_site_file(url)

    def test_fetches_only_the_expected_pages_in_both_languages(self):
        with patch("browser_checks.urlopen", side_effect=lambda url, timeout: response(url)) as fetch, \
                patch("browser_checks.print"):
            check_published("current")
        targets = [args.args[0] for args in fetch.call_args_list]
        self.assertCountEqual(targets, [PAGES + prefix + route for prefix in ("", "ja/")
                                        for route in ("", "playground/", *(g[0] for g in guides(bool(prefix))))])

    def test_one_mixed_page_fails_during_preflight(self):
        url = PAGES + "ja/docs/"
        for invalid in ({"language": "en"}, {"revision": "stale"}, {"canonical": PAGES + "ja/"}):
            def fetch(target, timeout):
                return response(target, **invalid) if target == url else response(target)

            with self.subTest(invalid=invalid), patch("browser_checks.urlopen", side_effect=fetch):
                with self.assertRaisesRegex(ValueError, "ja/docs/ expected ja at current"):
                    check_published("current")

    def test_refuses_a_redirect_or_failed_request(self):
        with patch("browser_checks.urlopen", return_value=response(PAGES + "ja/")):
            with self.assertRaisesRegex(ValueError, "returned 200 at"):
                check_published("current")
        with patch("browser_checks.urlopen", side_effect=TimeoutError("timed out")):
            with self.assertRaisesRegex(RuntimeError, "Could not read https://.*timed out"):
                check_published("current")
