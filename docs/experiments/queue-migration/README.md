# Check queue identity across configuration formats

[日本語](README.ja.md) · [Results](result.txt)

Two queues numbered 7 cannot identify a unique correction cell. In both file formats the first row could point to an ambiguous field, while errors on the later row disappeared. Across 384 deliberately selected inputs the fix removed 72 ambiguous targets and 68 missing causes. Eight valid migrations and 376 rejections stayed unchanged. The three integer arguments captured for Budget cannot express row identity.

Follow the [commands](README.ja.md#追試) with two disposable worktrees. The script rebuilds their app outputs for synthetic capture and testing. Do not distribute these builds. The comparison executes trusted code and uses finite samples. It does not establish equivalence.

[Browser check](browser.py) · [Output](browser.txt). Run `python3 -B browser.py /path/to/checkout` with Playwright and Chromium after a normal Release build of ConfigurationEditor. The server binds to loopback for the test. The first visible message, failed import state, ordered dispatch, v2 export and history matched in eight scenarios per build. The UI shows only the first reason. Checking the complete collection of returned issues separately is necessary to catch the lost reasons and ambiguous targets.
