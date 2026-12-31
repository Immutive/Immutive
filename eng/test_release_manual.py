"""Only a verified main checkout may turn a manual request into a new tag."""
from unittest import TestCase, mock

from eng import release_handoff as release


class ManualRelease(TestCase):
    tag = "immutability/v1.0.0-alpha.1"
    sha = "a" * 64

    def setUp(self):
        self.env = dict(GITHUB_REPOSITORY="Immutive/Immutive", GITHUB_SHA=self.sha,
                        GITHUB_EVENT_NAME="workflow_dispatch", GITHUB_REF_TYPE="branch",
                        GITHUB_REF_NAME="main", RELEASE_TAG=self.tag, RELEASE_COMMIT=self.sha)

    def test_both_triggers_select_the_same_product(self):
        for tag in ("immutability/v2.0.0-alpha.1", "structuralview/v2.0.0-alpha.1",
                    "invariants/v2.0.0-alpha.1", "valuecollections/v2.0.0-alpha.1",
                    "rollingstatistics/v1.0.0-alpha.1", "purity/v1.0.0", "purity/v1.1.0-alpha.1", "purity/v1.1.0-alpha.2",
                    "purity/v1.1.0-alpha.3",
                    "statemachines/v1.0.0-rc.1"):
            manual = dict(self.env, RELEASE_TAG=tag)
            pushed = dict(self.env, GITHUB_EVENT_NAME="push", GITHUB_REF_TYPE="tag", GITHUB_REF_NAME=tag,
                          RELEASE_TAG="", RELEASE_COMMIT="")
            self.assertEqual(release.requested_tag(manual, self.sha), (tag, True))
            self.assertEqual(release.requested_tag(pushed, self.sha), (tag, False))

    def test_approved_purity_alpha_on_main(self):
        tag = "purity/v1.1.0-alpha.1"
        self.assertEqual(release.requested_tag(dict(self.env, RELEASE_TAG=tag), self.sha), (tag, True))
        self.assertEqual(release.selection(tag, ["purity/v1.0.0"]), ("purity", "1.1.0-alpha.1"))

    def test_approved_purity_second_alpha_on_main(self):
        tag = "purity/v1.1.0-alpha.2"
        self.assertEqual(release.requested_tag(dict(self.env, RELEASE_TAG=tag), self.sha), (tag, True))
        self.assertEqual(release.selection(tag, ["purity/v1.0.0", "purity/v1.1.0-alpha.1"]),
                         ("purity", "1.1.0-alpha.2"))

    def test_approved_purity_third_alpha_on_main(self):
        tag = "purity/v1.1.0-alpha.3"
        prior = ["purity/v1.0.0", "purity/v1.1.0-alpha.1", "purity/v1.1.0-alpha.2"]
        self.assertEqual(release.requested_tag(dict(self.env, RELEASE_TAG=tag), self.sha), (tag, True))
        self.assertEqual(release.selection(tag, prior), ("purity", "1.1.0-alpha.3"))

    def test_approved_purity_stable_on_main(self):
        tag = "purity/v1.0.0"
        self.assertEqual(release.requested_tag(dict(self.env, RELEASE_TAG=tag), self.sha), (tag, True))
        self.assertEqual(release.selection(tag, []), ("purity", "1.0.0"))

    def test_approved_immutability_stable_on_main(self):
        for tag in ("immutability/v1.0.0", "immutability/v1.0.1", "immutability/v1.1.0"):
            with self.subTest(tag=tag):
                self.assertEqual(release.requested_tag(dict(self.env, RELEASE_TAG=tag), self.sha), (tag, True))

    def test_invalid_request_stops_before_packing(self):
        for change in (dict(GITHUB_REPOSITORY="example/other"), dict(GITHUB_REF_NAME="feature"),
                       dict(GITHUB_EVENT_NAME="pull_request"), dict(GITHUB_REF_TYPE="tag"),
                       dict(RELEASE_COMMIT="a" * 10), dict(RELEASE_COMMIT="b" * 64),
                       dict(RELEASE_TAG=""), dict(RELEASE_TAG="immutability/v1.0.2"),
                       dict(RELEASE_TAG="immutability/v1.0.0-preview.1"), dict(RELEASE_TAG=self.tag + "\n")):
            with self.subTest(change=change), self.assertRaises(ValueError):
                release.requested_tag(dict(self.env, **change), self.sha)
        with self.assertRaises(ValueError):
            release.requested_tag(self.env, "b" * 64)

    def test_create_once_after_verification(self):
        api = mock.Mock()
        head = {"object": {"sha": self.sha}}
        row = {"ref": "refs/tags/" + self.tag, "object": {"type": "commit", "sha": self.sha}}
        api.request.side_effect = [head, [], [], row]
        release.create_tag(api, self.tag, self.sha, None)
        api.request.assert_called_with("git/refs", "POST", ref=row["ref"], sha=self.sha)
        api.request.reset_mock()
        draft = dict(tag_name=self.tag, draft=True, body="[CI](https://github.com/Immutive/Immutive/actions/runs/123)")
        api.request.side_effect = [head, [row], [draft]]
        release.create_tag(api, self.tag, self.sha, "123")
        self.assertEqual(api.request.call_count, 3)

    def test_no_overwrite_or_publication_from_a_stale_checkout(self):
        head = {"object": {"sha": self.sha}}
        row = {"ref": "refs/tags/" + self.tag, "object": {"type": "commit", "sha": self.sha}}
        for retry, responses in [
            (None, [{"object": {"sha": "b" * 64}}]),
            (None, [head, [row]]),
            ("123", [head, [dict(row, object=dict(type="commit", sha="b" * 64))]]),
            ("123", [head, [row], []]),
            ("123", [head, [row], [dict(tag_name=self.tag, draft=True,
                                        body="[CI](https://github.com/Immutive/Immutive/actions/runs/1234)")]]),
            (None, [head, [dict(row, ref="refs/tags/immutability/v1.0.0-beta.1")]]),
            (None, [head, [], [dict(tag_name=self.tag, draft=True)]]),
        ]:
            api = mock.Mock()
            api.request.side_effect = responses
            with self.subTest(responses=responses), self.assertRaises(ValueError):
                release.create_tag(api, self.tag, self.sha, retry)
            self.assertTrue(all(len(c.args) == 1 for c in api.request.call_args_list))
