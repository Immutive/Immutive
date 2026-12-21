import unittest
from nuget_publication_request import select, validate
from release import REPOSITORY


class NuGetRequestTests(unittest.TestCase):
    def setUp(self):
        self.data = {"schema": 1, "tag": "v1.0.0", "dry_run": True, "nuget_user": "P-tan"}
        self.env = {"GITHUB_REPOSITORY": REPOSITORY, "GITHUB_REF": "refs/heads/main",
                    "GITHUB_EVENT_NAME": "push"}

    def test_explicit_dry_run_and_publish(self):
        self.assertEqual(self.data, select(self.env, lambda: self.data))
        data = {**self.data, "dry_run": False}
        self.assertEqual(data, select(self.env, lambda: data))

    def test_invalid_request(self):
        for bad in ({}, {**self.data, "schema": True}, {**self.data, "tag": "v1.0.0-rc.1"},
                    {**self.data, "dry_run": "false"}, {**self.data, "nuget_user": "x\nfoo=bar"},
                    {**self.data, "nuget_user": "user@example.com"}, {**self.data, "extra": 1},
                    {**self.data, "dry_run": False, "nuget_user": ""}):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                validate(bad)

    def test_only_main_and_expected_events(self):
        for override in ({"GITHUB_REF": "refs/heads/dev"}, {"GITHUB_REPOSITORY": "other/repo"},
                         {"GITHUB_EVENT_NAME": "pull_request"}):
            with self.subTest(override=override), self.assertRaises(ValueError):
                select({**self.env, **override}, lambda: self.data)

    def test_dispatch_does_not_read_request_file(self):
        env = {**self.env, "GITHUB_EVENT_NAME": "workflow_dispatch", "INPUT_DRY_RUN": "true",
               "INPUT_TAG": "v1.0.0", "INPUT_NUGET_USER": ""}
        self.assertTrue(select(env, lambda: self.fail("unexpected file read"))["dry_run"])
        with self.assertRaises(ValueError):
            select({**env, "INPUT_DRY_RUN": ""}, lambda: self.data)
