import unittest
from copy import deepcopy
from pathlib import Path

if __package__:
    from . import handover as h
else:
    import handover as h


class Transfer(unittest.TestCase):
    def test_complete_mapping_and_ledger(self):
        rows = h.read('handover.json')
        links = h.mapping(rows)
        self.assertEqual(32, sum(r['openChecks'] for r in rows if r['source'] != '.github'))
        table = (Path(h.HERE).parent / 'docs/backlog.md').read_text(encoding='utf-8').splitlines()
        for row in rows:
            repo, n = row['source'], row['number']
            link = f"{h.ORG}{repo}/{'pull' if 'head' in row else 'issues'}/{n})"
            target = h.MONO + str(links[repo, n]) + ')'
            self.assertEqual(1, sum(link in line and target in line for line in table))

    def test_reject_drop_duplicate_reassignment_and_lost_comment(self):
        rows = h.read('handover.json')
        for edit in ('drop', 'duplicate', 'prototype', 'comment'):
            bad = deepcopy(rows)
            if edit == 'drop':
                bad.pop()
            if edit == 'duplicate':
                bad[1] = bad[0]
            if edit == 'prototype':
                next(x for x in bad if 'head' in x)['to'] = 6
            if edit == 'comment':
                next(x for x in bad if x['comments'])['comments'].pop()
            with self.subTest(edit), self.assertRaises(ValueError):
                h.mapping(bad)

    def test_reject_missing_or_corrupt_evidence(self):
        url = h.ORG + 'StructuralView/issues/16'
        comment = dict(html_url=url + '#issuecomment-123', id=123, body="test result")
        row = dict(source="StructuralView", number=16, to=8, openChecks=1,
                   body=h.digest("- [ ] Verify"), comments=[dict(id=123, hash=h.digest(comment['body']))])
        target = dict(html_url=h.MONO + "8", body=url + " " + comment['html_url'])
        src = dict(html_url=url, state="closed", comments=1, body="> **移管先**　[Immutive/Immutive #8](" + target['html_url']
                   + ")。以後の作業と判定はこちらに記録します。以下は移行時の原記録です。\n\n- [ ] Verify")

        def fetch(repo, path):
            return [comment] if "comments" in path else src

        h.verify(row, fetch, target)
        for obj, key, value in [(src, 'state', 'open'), (target, 'body', url),
                                (src, 'comments', 0), (comment, 'body', 'rewritten'),
                                (src, 'body', '- [ ] Verify'), (src, 'body', src['body']+'!')]:
            old = obj[key]
            obj[key] = value
            with self.subTest(key), self.assertRaises(ValueError):
                h.verify(row, fetch, target)
            obj[key] = old

class LegacyHeads(unittest.TestCase):
    def test_accept_only_exact_merged_notices(self):
        pins = h.read("notices.json")
        original = h.read("upstream.json")
        live = {}
        for i, (repo, pin) in enumerate(pins.items()):
            sha = str(i) * 64
            live[repo, f"pulls/{pin['pull']}"] = dict(merged=True, merge_commit_sha=sha,
                                                     base=dict(ref='main'), head=dict(sha=pin['head']))
            live[repo, 'git/commits/' + sha] = dict(sha=sha, tree=dict(sha=pin['tree']),
                    parents=[dict(sha=original[repo]['main']), dict(sha=pin['head'])])

        def check():
            return h.upstream.reviewed_notices(original, lambda r, p: live[r, p])

        self.assertNotEqual(check()[repo]['main'], original[repo]['main'])
        for obj, name, replacement in [(live[repo, f"pulls/{pin['pull']}"], 'merged', False),
                                       (live[repo, 'git/commits/' + sha], 'tree', dict(sha='a'*64)),
                                       (live[repo, 'git/commits/' + sha], 'parents', [])]:
            old = obj[name]
            obj[name] = replacement
            with self.assertRaises(ValueError):
                check()
            obj[name] = old
