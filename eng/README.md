# Development commands

[日本語](README.ja.md) · [Agent instructions](../AGENTS.md) · [Verification](../docs/verification.md)

Run [dev.py](dev.py) from the repository root with Python 3.12 and Git. Commands return a nonzero status on failure. A failed step stops the sequence. Use `python eng/dev.py check --help` to list checks.

```sh
python eng/dev.py resume
python eng/dev.py check quick
python eng/dev.py check bookmarks --base origin/main
```

| After `python eng/dev.py` | What it does |
|---|---|
| `resume` | Read the version, design principles, Git status, last commit and changes. Check issues and PRs separately. |
| `check quick` | Run the pre-build part of [verify.py](verify.py), including the Python tests, project list, paired guides and examples. No .NET build. |
| `check contracts` | Run quick checks, build and exercise the contracts, examples and package. Add `--aot` for the Linux x64 Native AOT path. |
| `check bookmarks --base REF` | Check old guide paths, heading IDs and explicit anchors against the working tree. Uses the site packages for Markdown. |
| `check site --base REF` | Check bookmarks, build the site and test it in Chromium. [Setup and expected results](../site/README.md) |
| `check browser` | Repeat the browser checks on the local build. Rebuild with `check site` after changing its inputs. |
| `check release PACKAGE --sha256 HASH` | Check a download against the packaging workflow digest, the local release tag and the Release build. [Steps](../docs/distribution.md#check-a-downloaded-file) |
| `check published` | Read the live Pages site over HTTPS. Verify URLs, language and revision against HEAD before testing the published app. No deployment. |
| `check pr NUMBER` | With authenticated GitHub CLI, check a clean checkout, a same-repository PR to main, fast-forward ancestry, merge status and the latest Verify run. Review comments and recheck the head before integrating. |

`REF` defaults to local `origin/main`. No fetch is implicit. Use a known previous commit when both refs point at the same revision. CI uses the PR base or the previous main commit. Keep old anchors with `<a id="old-heading"></a>`. The check applies the current renderer to both sets of sources. If routing or slug generation changes, also compare the generated sites.

Add `--full` to `check site` or `check browser` to exercise every input, search destination and four viewport widths locally. Ordinary CI tests every example at 7 and 33 in Chromium and checks all inputs in .NET. These checks do not measure usability.

## Commit under an agreed identity

Run `git config --local structuralview.agentIdentity "Name <email>"` once, substituting the agreed name and email. Keep this value outside version control. It does not change Git's author or committer. Review and stage only the intended files first.

```sh
python eng/dev.py check identity
python eng/dev.py commit -m "Check old guide links"
```

The commit command checks whitespace and both identities, runs Git with hooks enabled, then checks both identities again and compares the committed tree with the reviewed index. A failure after creation leaves the commit in place. Inspect HEAD before any push. No command pushes or merges.

## Add a check

Reuse an existing verb and target when possible. Give new behavior a reproducible input, a clear failure and a test that distinguishes it from nearby valid behavior. For example, [the bookmark tests](../site/test_bookmarks.py) remove a heading and then retain its ID. Keep decisions about compatibility, expected results and publication with the reviewer.
