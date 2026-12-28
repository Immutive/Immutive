"""Check the Japanese development dashboard with deterministic, isolated GitHub responses."""
from datetime import datetime, timedelta, timezone
from urllib.parse import parse_qs, urlsplit

from playwright.sync_api import expect


def check_status(page, base, screens, products):
    repo = "Immutive/Immutive"
    prefix = "/repos/" + repo
    width = page.viewport_size["width"]
    now = datetime.now(timezone.utc).replace(microsecond=0)
    when = (now - timedelta(minutes=5)).strftime("%Y-%m-%dT%H:%M:%SZ")
    title = "入力例 <i>未確定</i> " + "LongIdentifier" * 8
    decision = dict(number=41, title=title, state="open", body="", updated_at=when, created_at=when,
                    html_url=f"https://github.com/{repo}/issues/41", labels=[{"name": "decision"}])
    if width in (390, 1280):
        decision["status"] = {"name": "In review"}

    def task(number, *labels):
        return dict(decision, number=number, title=f"Task {number}",
                    html_url=f"https://github.com/{repo}/issues/{number}",
                    labels=[{"name": label} for label in ("area-StructuralView", "ready", *labels)])

    def connected(body):
        newline = "\r\n" if "\r\n" in body else "\n"
        paragraph = newline * 2
        opening, _, rest = body.partition(paragraph)
        sections = [opening, "**目的** 編集担当者が変更した行を確認できる", rest.rstrip(), "## 関係" + newline + "- 親 #247"]
        return paragraph.join(section for section in sections if section)

    tasks = [task(51, "priority-A", "release-StructuralView-1.1.0"), task(52, "priority-S"),
             task(53, "priority-S", "in-progress"), task(54, "priority-S", "blocked"),
             task(55, "priority-S", "decision"), task(56, "priority-S", "incident"), task(57), task(58, "priority-B")]
    tasks[-1]["labels"] = [{"name": "area-StructuralView"}, {"name": "priority-B"}]
    header = "**概要** 行の更新\n**現状** 変更行を識別  \n**次の作業** 保存順を比較"
    decision["body"] = connected(header + "\n**判断事項** 表示順を決める")
    tasks[0]["body"] = header.replace("変更行を識別", "対象版を確認") + "\n\n## 過去の計画\n\n" + header
    tasks[1]["body"] = header + "\n\n**現状** 過去の状態"
    tasks[2]["body"] = "\n " + header.replace("変更行を識別", "<i>編集中</i> " + "x" * 120) + "\n\n"
    tasks[3]["body"] = (header + "\n**再開条件** 依存先を更新\n\n本文").replace("\n", "\r\n")
    tasks[4]["body"] = header + "\n**判断事項** 並び順を維持するか\n\n"
    tasks[5]["body"] = header + "\n**次の作業** 重複\n\n"
    tasks[6]["body"] = (header + "\n**再開条件** 実例の提供\n\n## 受入条件\n\n"
                        "- [x] 確認済み\n- [ ] 残件\n\n  ```md\n## 受入条件\n- [x] 例\n  ```\n\n## 履歴\n- [x] 過去の項目")
    tasks[7]["body"] = tasks[6]["body"]
    tasks[2]["body"] += ("## 再現例\n\n```csharp\nvar reply = \"OK\";\n```\n\n"
                         "## 受入条件\n\n- [ ] 表示\n- [ ] 保存\n- [ ] 復元")
    tasks[1]["body"] += "\n## 受入条件\n\n<!-- 旧例\n- [x] 過去のチェック\n-->"
    for item in tasks:
        item["body"] = connected(item["body"])
    merged = dict(number=42, title="在庫の診断を統合", state="closed", body="", labels=[],
                  html_url=f"https://github.com/{repo}/pull/42", created_at=when, updated_at=when,
                  closed_at=when, pull_request={"merged_at": when})
    merged["body"] = "Refs #53 · #52\n\n## 利用者にとっての変更\n\n旧形式の効果。\n\n## 検査と残件"
    summary = ("**変更概要** 設定を編集  \r\n**利用者への効果** 同じ行に戻る  \r\n"
               "**検証結果** 往復を確認  \r\n**残る課題** 大量データは未検証  \r\n\r\n")
    context = ("**変更の背景** 並べ替えた後に設定を保存すると別の行に戻り、編集した行を再び探す必要があった。  \r\n"
               "**妥当性の根拠** 行番号は並べ替えで変わるため、保存の前後で変わらない識別子を使う。  \r\n\r\n")
    detail = "## 利用者にとっての変更\n\nRefs #56"
    pr = dict(merged, number=43, title="設定の往復編集", pull_request={}, state="open", closed_at=None,
              body="Refs #53\r\nCloses #52\r\n\r\n" + summary + context + detail)
    draft = dict(pr, number=44, title="計画中", draft=True,
                 body="Refs Other/Other#56\n\n" + summary + detail)
    sha = "c" * 40
    old = dict(id=12, name="Product checks", event="push", head_branch="main", head_sha="a" * 40,
               html_url=f"https://github.com/{repo}/actions/runs/12", status="completed",
               conclusion="success", created_at=when, updated_at=when)
    run = dict(old, head_sha=sha, event="pull_request", run_number=8, run_attempt=1,
               workflow_id=9, pull_requests=[{"number": 43, "head": {"sha": sha}}])
    runs = [old, dict(run, id=13, head_sha="d" * 40, name="別のコミット"),
            dict(run, id=14, pull_requests=[{"number": 45}], name="別のPR"),
            dict(run, id=15, status="in_progress", conclusion=None, run_number=9),
            dict(run, id=16, run_attempt=3, name="前の実行"),
            dict(run, id=17, workflow_id=10, name="サイト", conclusion="failure"),
            dict(run, id=18, workflow_id=11, name="共通検査"),
            dict(run, id=19, workflow_id=12, name="古い成功"),
            dict(run, id=20, workflow_id=12, run_number=9, pull_requests=[])]
    limited = False
    mode = "normal"
    held = [dict(tasks[3], labels=[{"name": "area-StructuralView"}, {"name": "priority-S"}, {"name": "blocked"}]),
            dict(tasks[4], labels=[{"name": "priority-A"}, {"name": "decision"}]), tasks[7]]
    needs_check = [dict(task(61, "priority-S"), title="版別品質報告の対象確認",
                       labels=[{"name": "ready"}, {"name": "priority-S"}]),
                   dict(task(62, "priority-S", "priority-A"), title="同時編集の受入条件確認")]
    for item in needs_check:
        item["body"] = connected(header)

    def candidate(number, priority, current, action):
        body = f"**概要** 保存の改善  \n**現状** {current}  \n**次の作業** {action}\n\n## 受入条件"
        return dict(task(number, "priority-" + priority), body=connected(body))

    candidates = [
        candidate(63, "A", "更新件数で割当が変わる", "効果を測る PoC で実際の履歴と比較する"),
        candidate(64, "A", "取消時の復元方法が未確認", "実現性を確かめる PoC で失敗時の復元を試す"),
        candidate(65, "S", "応答を失うと注文が重複する", "二重登録を防ぎ、再試行で確認する"),
    ]

    def linked(number, relations="- 親 #247", purpose="編集担当者が変更した行を確認できる", status="ready"):
        purpose_line = f"**目的** {purpose}\n\n" if purpose else ""
        body = header + "\n\n" + purpose_line + ("## 関係\n\n" + relations if relations else "")
        labels = [{"name": name} for name in ("area-StructuralView", "priority-A", status) if name]
        return dict(task(number), body=body, labels=labels)

    principle = dict(linked(247, "", status=None), title="Immutive の理念",
                     body=header + "\n**再開条件** 子の成果を確認\n\n**目的** 開発者が変更を安全に届けられる\n\n")
    quoted = "本文 #72\n```md\n## 関係\n- 先行 #72\n```\n<!--\n## 関係\n- 親 #71\n-->"
    links = [linked(71, "- 親 #247\n- 関連 #76"), linked(72, "- 親 #71"), linked(73, "- 親 #71\r\n- 先行 #72"),
             linked(74, "- 親 #247\n- 先行 #999"), linked(75, "- 親 #247\n- 先行 #81"),
             linked(76, "- 親 #247\n- 先行 #80"), dict(task(77, "priority-A"), body=connected(header + "\n\n" + quoted))]
    goal = linked(101, "- 親 #247\n- 先行 #106", "出荷担当者が誤配送を防げる", status=None)
    goals = [goal, linked(102, "- 親 #101", "出荷担当者が宛先の変更を見つけられる", status=None),
             linked(103, "- 親 #102", "照合担当者が変更前の住所を読める"),
             linked(104, "- 親 #102", status="in-progress"), linked(105, "- 親 #247\n- 関連 #101"),
             linked(106), linked(107)]
    invalid = [linked(91, "- 親 #92"), linked(92, "- 親 #91"), linked(93, "- 親 #92 #91"),
               linked(94, "- 親 #247\n- 先行 #95"), linked(95, "- 親 #247\n- 先行 #94"), linked(96, "- 関連 #96"),
               linked(109, ""), dict(task(110, "priority-A"), body=header), linked(119, "- 親 #109"),
               linked(111, "- 親 #999"), linked(112, "- 親 #80"), linked(113, "- 親 #81"),
               linked(114, "- 親 #120"), linked(120, status="blocked"),
               linked(115, "- 親 #93"), linked(116, "- 親 #121"), linked(121, purpose=None, status=None),
               linked(117, "- 親 #122", purpose=None), linked(122, status=None), linked(118, "- 親 #91")]

    closed_queries = []
    include_closed = False

    def github(route):
        url = urlsplit(route.request.url)
        headers = {"Access-Control-Allow-Origin": "*", "Access-Control-Allow-Headers": "*"}
        if route.request.method == "OPTIONS":
            return route.fulfill(status=204, headers=headers)
        if route.request.method != "GET" or "authorization" in route.request.headers:
            raise AssertionError("Status must use anonymous reads")
        if url.path == "/search/issues":
            query = parse_qs(url.query)["q"][0]
            if "repo:" + repo not in query or ("is:issue" in query) == ("is:pr" in query):
                raise AssertionError(f"Expected one repository and one type per query: {query}")
            if mode in ("unavailable", "stale") and "is:open" in query:
                return route.fulfill(status=503, headers=headers, json={})
            if "is:pr" in query:
                rows = ([pr, draft] if mode in ("normal", "pr-only") else []) if "is:open" in query else [merged]
            elif "is:closed" in query:
                assert include_closed, "Fetching closed issues requires an explicit request"
                closed_queries.append(query)
                if parse_qs(url.query).get("page") == ["2"]:
                    rows = [dict(linked(108, status=None), state="closed", state_reason="not_planned",
                                 body="**目的** 過去の入力を比較できる\n\n旧記録\n\n## 関係\n\n- 親 #101", closed_at=when)]
                else:
                    rows = [dict(linked(n, "- 親 #108", status=None), state="closed",
                                 state_reason="completed", closed_at=when) for n in range(300, 400)]
            elif "is:open" in query:
                assert "status:" not in query
                rows = [decision, *tasks] if mode == "normal" else held if mode in ("held", "partial") else []
                if mode == "needs-check":
                    rows = needs_check
                if mode == "ready-one":
                    rows = [tasks[1]]
                if mode == "priorities":
                    rows = candidates
                if mode == "relations":
                    rows = links
                if mode == "purpose":
                    rows = goals
                if mode == "invalid-relations":
                    rows = invalid
                if rows:
                    rows = [principle, *rows]
                if mode == "root-only":
                    rows = [principle]
            elif mode in ("relations", "invalid-relations"):
                rows = [dict(linked(n, status=None), state="closed", state_reason=reason, closed_at=when)
                        for n, reason in ((80, "completed"), (81, "not_planned"))]
            else:
                rows = [decision]
            data = dict(total_count=151 if merged in rows else len(rows), incomplete_results=False, items=rows)
            if "is:closed" in query:
                data["total_count"] = 101
            if "is:open" in query and mode in ("partial", "partial-empty"):
                data["incomplete_results"] = True
            if "is:open" in query and mode == "truncated" and "is:issue" in query:
                data.update(total_count=101, items=[principle, *held[:2], links[0]])
            if "is:open" in query and mode == "malformed" and "is:issue" in query:
                data.update(total_count=-1)
        elif url.path == prefix + "/git/ref/heads/main":
            data = {"object": {"sha": "b" * 40}}
        elif url.path == prefix + "/pulls":
            assert parse_qs(url.query)["state"] == ["open"]
            data = [dict(number=n, state="open", head={"sha": sha}, updated_at=when) for n in (43, 44)]
        elif url.path == prefix + "/actions/runs":
            if limited:
                return route.fulfill(status=429, headers={**headers, "Retry-After": "120"}, json={})
            data = dict(total_count=len(runs), workflow_runs=runs)
        else:
            raise AssertionError(f"Unexpected dashboard endpoint {url.path}")
        route.fulfill(headers=headers, json=data)

    page.route("https://api.github.com/**", github)
    page.goto(base + "status/ja/")
    expect(page.locator("html")).to_have_attribute("lang", "ja")
    expect(page.locator("h1")).to_have_text("開発状況")
    expect(page.locator("#attention")).to_contain_text("<i>未確定</i>")
    expect(page.locator("#attention i")).to_have_count(0)
    expect(page.locator("#ready")).to_have_text("2")
    expect(page.locator("#open-issues")).to_have_text("10")
    expect(page.locator("#backlog-count")).to_have_text("2")
    expect(page.locator("#work-warnings")).to_contain_text("優先度がありません")
    expect(page.locator("#work-warnings")).to_contain_text("状態ラベルの競合")
    expect(page.locator('#work-warnings a[href$="/57"]')).to_have_count(1)
    expect(page.locator("#started")).to_have_text("1")
    expect(page.locator("#tasks .entry")).to_have_count(5)
    card = page.locator("#tasks article").filter(has_text=pr["title"])
    for text in ("設定を編集", "同じ行に戻る", "往復を確認", "大量データは未検証", "CI cccccccc"):
        expect(card).to_contain_text(text)
    labels = ["変更概要", "利用者への効果", "検証結果", "残る課題"]
    expect(card.locator(".work-info strong")).to_have_text(
        ["変更概要", "変更の背景", "妥当性の根拠", *labels[1:]])
    for text in ("編集した行を再び探す必要があった。", "保存の前後で変わらない識別子を使う。"):
        line = card.locator(".work-info").filter(has_text=text)
        expect(line).to_be_visible()
        assert line.evaluate("el => el.scrollHeight <= el.clientHeight + 1"), f"Clipped PR context at {width}px"
    expect(card.locator(".crosslinks a")).to_have_count(2)
    expect(card.locator('a[href$="/issues/53"]')).to_have_count(1)
    expect(card.locator('a[href$="/issues/52"]')).to_have_count(1)
    expect(card.locator(".check")).to_have_count(3)
    expect(card).not_to_contain_text("古い成功")
    for n, result in ((15, "実行中"), (17, "失敗"), (18, "成功")):
        expect(card.locator(f'a[href$="/actions/runs/{n}"]')).to_contain_text(result)
    other_pr = page.locator("#tasks article").filter(has_text=draft["title"])
    expect(other_pr).to_contain_text("下書き")
    expect(other_pr).to_contain_text("CI 未確認")
    expect(other_pr.locator(".crosslinks a")).to_have_count(0)
    expect(page.locator('#tasks .crosslinks a[href$="/pull/43"]')).to_have_count(2)
    expect(page.locator('#tasks .crosslinks a[href$="/pull/42"]')).to_have_count(2)
    expect(page.locator("#events")).to_contain_text("旧形式の効果。")
    expect(page.locator("a a")).to_have_count(0)
    for index, number in enumerate((53, 52, 51), start=2):
        expect(page.locator("#tasks .entry").nth(index)).to_contain_text(f"Task {number}")
    active, ready, legacy = page.locator("#tasks .entry").all()[2:]
    expect(active).to_contain_text("<i>編集中</i>")
    expect(active).to_contain_text("0 / 3 件")
    expect(active.locator("i")).to_have_count(0)
    expect(ready).to_contain_text("変更行を識別")
    expect(ready).to_contain_text("保存順を比較")
    expect(ready).not_to_contain_text("過去の状態")
    expect(ready).not_to_contain_text("受入チェック")
    expect(legacy).not_to_contain_text("変更行を識別")
    expect(page.locator('#attention a[href$="/54"]')).to_contain_text("依存先を更新")
    expect(page.locator('#attention a[href$="/55"]')).to_contain_text("並び順を維持するか")
    expect(page.locator("#attention")).not_to_contain_text("保存順を比較")
    expect(page.locator('#attention a[href$="/56"]')).not_to_contain_text("変更行を識別")
    expect(page.locator('#versions a[href*="release-StructuralView-1.1.0"]')).to_have_count(1)
    expect(page.locator("#pulls")).to_have_text("2")
    backlog = page.locator("#backlog")
    page.locator("#backlog > summary").press("Enter")
    expect(backlog.locator(".entry")).to_have_count(2)
    expect(backlog).to_contain_text("実例の提供")
    expect(backlog).to_contain_text("1 / 2 件")
    page.locator("#backlog > summary").press("Enter")
    expect(page.locator("#events .entry")).to_have_count(2)
    expect(page.locator("#activity")).to_contain_text(merged["title"])
    expect(page.locator("#changes")).to_contain_text("初回")
    if not page.evaluate("Number(localStorage.getItem('immutive.status.last')) > 0"):
        raise AssertionError("The initial visit must be saved even when history exceeds one page")
    # A successful run for an older commit gives no evidence about the current main.
    expect(page.locator("#ci")).to_contain_text("未確認")
    for product in products:
        expect(page.locator("#products")).to_contain_text(product)
    page.evaluate("document.fonts.ready")
    if page.evaluate("document.documentElement.scrollWidth > innerWidth + 1"):
        raise AssertionError(f"Dashboard overflow at {width}px")
    if screens:
        page.screenshot(path=screens / f"status-ja-{width}.png", full_page=True, animations="disabled")
    item = page.locator("#decisions details").first
    item.locator("summary").first.press("Enter")
    expect(item).to_have_js_property("open", True)
    # This disclosure is reconstructed on refresh, unlike the static Backlog.
    failure_summary = page.locator("#ci-failures > summary")
    failure_summary.press("Enter")
    scroll = page.evaluate("scrollY")
    page.locator("#refresh").evaluate("button => button.click()")
    expect(page.locator("#refresh")).to_be_enabled()
    expect(page.locator("#ci-failures")).to_have_js_property("open", True)
    expect(failure_summary).to_be_focused()
    assert abs(page.evaluate("scrollY") - scroll) <= 1
    expect(item).to_have_js_property("open", True)

    if width in (390, 1280):
        page.get_by_role("button", name="統合済み", exact=True).click()
        expect(page.locator("#events")).to_contain_text(merged["title"])
        expect(page.locator("#events")).not_to_contain_text(title)
        # This PR was both opened and merged between visits. Refresh must not erase that change.
        page.evaluate("localStorage.setItem('immutive.status.last', String(Date.now() - 3600000))")
        page.reload()
        changes = page.locator("#changes a").filter(has_text=merged["title"]).first
        expect(changes).to_have_js_property("href", merged["html_url"])
        expect(page.locator("#ci")).to_contain_text("未確認")
        limited = True
        page.locator("#refresh").click()
        expect(page.locator("#ci")).to_contain_text("取得できません")
        expect(card).to_contain_text("CI 未確認")
        expect(card.locator(".check")).to_have_count(0)
        expect(changes).to_have_js_property("href", merged["html_url"])

    mode = "needs-check"
    page.locator("#refresh").click()
    expect(page.locator("#ready")).to_have_text("0")
    expect(page.locator("#backlog-count")).to_have_text("1")
    expect(page.locator("#open-issues")).to_have_text("3")
    expect(page.locator("#work-warnings")).to_contain_text("担当分野がありません")
    expect(page.locator("#work-warnings")).to_contain_text("優先度が複数あります")
    expect(page.locator("#waiting")).to_have_js_property("open", True)
    expect(page.locator("#waiting")).to_contain_text("定型欄に未記載")

    # State labels, not missing metadata, define Backlog. A successful empty
    # candidate set must expose why other open issues are waiting.
    limited = False
    mode = "held"
    page.locator("#refresh").click()
    expect(page.locator("#ready")).to_have_text("0")
    expect(page.locator("#open-issues")).to_have_text("4")
    expect(page.locator("#backlog-count")).to_have_text("2")
    expect(page.locator("#work-status")).to_contain_text("未完了 Issue は 4 件")
    expect(page.locator("#waiting")).to_have_js_property("open", True)
    expect(page.locator("#waiting-items .entry")).to_have_count(4)
    for number, text in ((54, "依存先を更新"), (55, "並び順を維持するか"), (58, "実例の提供")):
        expect(page.locator(f'#waiting-items a.entry[href$="/{number}"]')).to_contain_text(text)
    expect(page.locator("#waiting-items .entry").first).to_contain_text("外部待ち S")
    expect(page.locator("#waiting")).not_to_contain_text("定型欄に未記載")
    expect(page.locator("#work-warnings")).to_be_empty()
    if screens:
        page.screenshot(path=screens / f"status-held-ja-{width}.png", full_page=True, animations="disabled")
    # Manual disclosure and focused controls survive redraws. Dispatch refresh
    # without moving focus to its button, just like the periodic refresh.
    page.locator("#waiting-summary").press("Enter")
    expect(page.locator("#waiting")).to_have_js_property("open", False)
    page.locator("#refresh").evaluate("button => button.click()")
    expect(page.locator("#refresh")).to_be_enabled()
    expect(page.locator("#waiting")).to_have_js_property("open", False)
    expect(page.locator("#waiting-summary")).to_be_focused()
    page.locator("#waiting-summary").press("Enter")
    issue_link = page.locator('#waiting-items a.entry[href$="/58"]')
    issue_link.focus()
    page.locator("#refresh").evaluate("button => button.click()")
    expect(page.locator("#refresh")).to_be_enabled()
    expect(issue_link).to_be_focused()
    expect(page.locator("#waiting")).to_have_js_property("open", True)
    # A new candidate hides the waiting panel, including its still-connected
    # summary. Both that control and a replaced child link need a visible exit.
    for source in (page.locator("#waiting-summary"), issue_link):
        source.focus()
        mode = "ready-one"
        page.locator("#refresh").evaluate("button => button.click()")
        expect(page.locator("#ready")).to_have_text("1")
        expect(page.locator("#waiting")).to_be_hidden()
        expect(page.locator("#availability")).to_be_focused()
        expect(page.locator("#availability")).to_be_visible()
        expect(page.locator("#availability")).to_be_in_viewport()
        mode = "held"
        page.locator("#refresh").evaluate("button => button.click()")
        expect(page.locator("#ready")).to_have_text("0")
        expect(page.locator("#waiting")).to_have_js_property("open", True)
    issue_link.focus()
    # Keep previous records after a failed refresh, including counts and links.
    mode = "stale"
    page.locator("#refresh").evaluate("button => button.click()")
    expect(page.locator("#open-issues")).to_have_text("4※")
    expect(page.locator("#inventory-note")).to_contain_text("前回の件数")
    expect(page.locator("#work-status")).to_contain_text("全体では確認できません")
    expect(issue_link).to_be_focused()
    expect(page.locator("#fresh")).to_contain_text("前回取得")
    for value in ("partial", "truncated"):
        mode = value
        page.locator("#refresh").click()
        expect(page.locator("#refresh")).to_be_enabled()
        expect(page.locator("#open-issues")).to_have_text("4+")
        expect(page.locator("#ready")).to_have_text("—")
        expect(page.locator("#work-status")).to_contain_text("全体では確認できません")
    # The missing child of #71 can disqualify it. Even "1+" would overstate the minimum.
    expect(page.locator('#tasks a.entry[href$="/issues/71"]')).to_contain_text("候補未確認")
    # A partially returned empty list and an unacquired list must never look like
    # all work has finished. Also reject malformed totals without replacing data.
    mode = "partial-empty"
    page.locator("#refresh").click()
    expect(page.locator("#open-issues")).to_have_text("—")
    expect(page.locator("#backlog-count")).to_have_text("—")
    expect(page.locator("#inventory-note")).to_contain_text("全件を取得できていません")
    mode = "malformed"
    page.locator("#refresh").click()
    expect(page.locator("#fresh")).to_contain_text("前回取得")
    expect(page.locator("#work-status")).not_to_contain_text("未完了 Issue は0件")
    mode = "unavailable"
    page.reload()
    expect(page.locator("#inventory-note")).to_contain_text("0件ではありません")
    expect(page.locator("#open-issues")).to_have_text("—")
    expect(page.locator("#versions")).to_contain_text("件数未確認")
    mode = "empty"
    page.locator("#refresh").click()
    expect(page.locator("#open-issues")).to_have_text("0")
    expect(page.locator("#backlog-count")).to_have_text("0")
    expect(page.locator("#work-status")).to_contain_text("未完了 Issue は0件")
    expect(page.locator("#waiting")).to_be_hidden()
    # The same summary must survive missing, unfinished or duplicate context.
    merged["body"] = pr["body"].replace("\r\n", "\n")
    pr["body"] = "Refs #53\n\n" + summary + detail + "\n\n" + context
    draft["body"] = ("Refs #52\n\n" + summary + context.split("**妥当性の根拠**")[0] +
                     "**妥当性の根拠** <!-- 未記入 -->\n\n" + detail)
    mode = "pr-only"
    page.locator("#refresh").click()
    expect(page.locator("#open-issues")).to_have_text("0")
    expect(page.locator("#pulls")).to_have_text("2")
    expect(page.locator("#work-status")).to_contain_text("未統合 PR は 2 件あります")
    expect(page.locator("#events")).to_contain_text("保存の前後で変わらない識別子を使う。")
    expect(page.locator("#recent-decisions")).not_to_contain_text(merged["title"])
    for old_card in (card, other_pr):
        expect(old_card.locator(".work-info strong")).to_have_text(labels)
        expect(old_card.locator(".crosslinks a")).to_have_count(1)
    draft["body"] = "Refs #52\n\n" + summary + context.replace("妥当性の根拠", "変更の背景") + detail
    page.locator("#refresh").click()
    expect(page.locator("#refresh")).to_be_enabled()
    expect(other_pr.locator(".work-info strong")).to_have_text(labels)
    if page.evaluate("document.documentElement.scrollWidth > innerWidth + 1"):
        raise AssertionError(f"Dashboard state overflow at {width}px")
    # Both kinds of PoC share priority A. The implementation comes first even with a later issue number.
    mode = "priorities"
    page.locator("#refresh").click()
    expect(page.locator("#ready")).to_have_text("3")
    cards = page.locator("#tasks .entry")
    expect(cards.locator(".tag")).to_have_text(["候補 S", "候補 A", "候補 A"])
    expected = [(65, "二重登録を防ぎ"), (63, "効果を測る PoC"), (64, "実現性を確かめる PoC")]
    for index, (number, action) in enumerate(expected):
        expect(cards.nth(index)).to_have_attribute("href", f"https://github.com/{repo}/issues/{number}")
        expect(cards.nth(index)).to_contain_text(action)
    guide = page.locator("#priority-guide")
    guide.locator("summary").press("Enter")
    expect(guide).to_have_js_property("open", True)
    expect(guide).to_contain_text("効果と実現性がともに高い")
    expect(guide).to_contain_text("実現性が不明")
    expect(guide).to_contain_text("効果が不明")
    if page.evaluate("document.documentElement.scrollWidth > innerWidth + 1"):
        raise AssertionError(f"Task priorities overflow at {width}px")
    if screens:
        page.screenshot(path=screens / f"status-priorities-ja-{width}.png", full_page=True, animations="disabled")
    guide.locator("summary").press("Enter")
    # Reverse links come from one declaration. Only an explicitly completed prerequisite clears a wait.
    mode = "relations"
    page.locator("#refresh").click()
    expect(page.locator("#open-issues")).to_have_text("8")
    expect(page.locator("#ready")).to_have_text("3")
    expect(page.locator("#relations-summary")).to_contain_text("6 件")
    page.locator("#relations-summary").press("Enter")

    def references(number, kind):
        return page.locator(f'#relation-items [data-issue="{number}"] [data-kind-ref="{kind}"] a')

    expect(references(71, "子")).to_have_count(2)
    expect(references(72, "親")).to_have_attribute("href", f"https://github.com/{repo}/issues/71")
    expect(references(72, "後続")).to_have_text("#73 未完了")
    expect(references(73, "先行")).to_have_text("#72 未完了")
    expect(references(74, "先行")).to_have_text("#999 未確認")
    expect(references(75, "先行")).to_contain_text("完了未確認")
    expect(references(76, "先行")).to_have_text("#80 完了")
    expect(references(76, "関連")).to_have_text("#71 未完了")
    expect(references(77, "親")).to_have_attribute("href", f"https://github.com/{repo}/issues/247")
    expect(references(77, "先行")).to_have_count(0)
    for n in (72, 76, 77):
        expect(page.locator(f'#tasks a.entry[href$="/issues/{n}"]')).to_have_count(1)
    expect(page.locator("a a")).to_have_count(0)
    if page.evaluate("document.documentElement.scrollWidth > innerWidth + 1"):
        raise AssertionError(f"Issue relations overflow at {width}px")
    if screens:
        page.screenshot(path=screens / f"status-relations-ja-{width}.png", full_page=True, animations="disabled")
    reference = references(73, "先行")
    reference.focus()
    page.locator("#refresh").evaluate("button => button.click()")
    expect(page.locator("#refresh")).to_be_enabled()
    expect(reference).to_be_focused()

    def purpose_warning(number):
        # Read the reason itself, not an issue number supplied by the ordinary relation links.
        return page.locator(f'#work-warnings > article:has(a.entry[href$="/issues/{number}"]) > .problem')

    def check_warning(number, origin):
        warning = purpose_warning(number)
        expect(warning).to_contain_text("目的")
        expect(warning).to_contain_text(f"#{origin}")

    def task_card(number):
        return page.locator(f'#tasks a.entry[href$="/issues/{number}"]')

    mode = "purpose"
    page.locator("#refresh").click()
    expect(page.locator("#open-issues")).to_have_text("8")
    expect(page.locator("#ready")).to_have_text("4")
    tree = page.locator("#purpose-tree")
    root = tree.locator(':scope > [data-purpose-issue="247"]')
    expect(tree.locator(":scope > [data-purpose-issue]")).to_have_count(1)
    expect(root.locator("#purpose-247")).to_contain_text(principle["title"])
    expect(root.locator("#purpose-247")).to_have_attribute("href", principle["html_url"])
    expect(root).to_contain_text("開発者が変更を安全に届けられる")
    expect(task_card(247)).to_have_count(0)
    branch = root
    for number, purpose in ((101, "出荷担当者が誤配送を防げる"), (102, "出荷担当者が宛先の変更を見つけられる"),
                            (103, "照合担当者が変更前の住所を読める")):
        branch = branch.locator(f'[data-purpose-issue="{number}"]')
        expect(branch).to_have_count(1)
        expect(branch.locator(f'a[href="https://github.com/{repo}/issues/{number}"]')).to_contain_text(f"Task {number}")
        expect(branch).to_contain_text(purpose)
    expect(task_card(103)).to_have_count(1)
    expect(page.locator("#work-warnings")).to_be_empty()
    # Open a single path from the keyboard. Siblings and unrelated branches must
    # disappear without losing the source links or the path on a refresh.
    page.locator("#collapse-goals").press("Enter")
    expect(tree.locator("#purpose-103")).to_be_hidden()
    page.locator('#tasks .trace[href="#purpose-103"]').press("Enter")
    expect(tree.locator("#purpose-103")).to_be_focused()
    expect(tree.locator(".goal:visible")).to_have_count(4)
    expect(root.locator("#purpose-247")).to_be_visible()
    expect(tree.locator("#purpose-104")).to_be_hidden()
    page.locator("#refresh").evaluate("button => button.click()")
    expect(page.locator("#refresh")).to_be_enabled()
    expect(tree.locator("#purpose-103")).to_be_focused()
    expect(tree.locator(".goal:visible")).to_have_count(4)
    if page.evaluate("document.documentElement.scrollWidth > innerWidth + 1"):
        raise AssertionError(f"Purpose chain overflow at {width}px")
    if screens:
        page.locator("#purposes").screenshot(path=screens / f"status-purpose-ja-{width}.png", animations="disabled")
    page.locator("#all-goals").press("Enter")
    page.locator("#expand-goals").press("Enter")
    expect(tree.locator("#purpose-104")).to_be_visible()
    expect(tree.locator("#purpose-105")).to_be_visible()
    # A decision two levels above affects both ready and active descendants.
    # A related task, the prerequisite and an independent sibling remain eligible.
    goal["labels"].append({"name": "decision"})
    page.locator("#refresh").click()
    expect(page.locator("#ready")).to_have_text("3")
    expect(task_card(103)).to_have_count(0)
    expect(task_card(104)).to_contain_text("作業中")
    for number in (103, 104):
        check_warning(number, 101)
    for number in (105, 106, 107):
        expect(task_card(number)).to_have_count(1)
        expect(purpose_warning(number)).to_have_count(0)
    goal["labels"].pop()
    page.locator("#refresh").click()
    expect(page.locator("#ready")).to_have_text("4")
    expect(task_card(103)).to_have_count(1)
    expect(page.locator("#work-warnings")).to_be_empty()

    principle["labels"].append({"name": "decision"})
    page.locator("#refresh").click()
    expect(page.locator("#ready")).to_have_text("0")
    for number in (103, 104, 105, 106, 107):
        check_warning(number, 247)
    expect(task_card(104)).to_contain_text("作業中")
    expect(page.locator("#tasks a.entry")).to_have_count(1)
    principle["labels"].pop()
    page.locator("#refresh").click()
    expect(page.locator("#ready")).to_have_text("4")
    expect(page.locator("#work-warnings")).to_be_empty()

    # Browsing completed work is opt-in. It must not affect open work or eligibility.
    toggle = page.locator("#include-closed")
    closed = root.locator('[data-purpose-issue="101"] [data-purpose-issue="108"]')
    expect(toggle).not_to_be_checked()
    expect(closed).to_have_count(0)
    assert not closed_queries
    include_closed = True
    toggle.check()
    expect(closed.locator("#purpose-108")).to_contain_text("Task 108")
    expect(closed.locator("#purpose-108")).to_have_attribute("href", f"https://github.com/{repo}/issues/108")
    expect(closed.locator('[data-purpose-issue="300"]')).to_contain_text("完了")
    expect(closed).to_contain_text("過去の入力を比較できる")
    expect(closed).to_contain_text("見送り")
    assert len(closed_queries) == 2
    expect(page.locator("#open-issues")).to_have_text("8")
    expect(page.locator("#ready")).to_have_text("4")
    toggle.uncheck()
    expect(closed).to_have_count(0)
    include_closed = False

    # Even a stray ready label must not turn the purpose itself into a task.
    mode = "root-only"
    principle["labels"].append({"name": "ready"})
    page.locator("#refresh").click()
    expect(page.locator("#open-issues")).to_have_text("1")
    expect(page.locator("#ready")).to_have_text("0")
    expect(task_card(247)).to_have_count(0)
    principle["labels"].pop()

    # A mistaken parent on the principle cannot promote a substitute root.
    mode = "purpose"
    original = principle["body"]
    principle["body"] += "## 関係\n\n- 親 #999"
    page.locator("#refresh").click()
    expect(page.locator("#unlinked-issues")).to_contain_text("Task 103")
    expect(tree.locator("[data-purpose-issue]")).to_have_count(0)
    check_warning(103, 247)
    expect(page.locator("#ready")).to_have_text("0")
    principle["body"] = original

    mode = "invalid-relations"
    page.locator("#refresh").click()
    expect(page.locator("#ready")).to_have_text("0")
    expect(page.locator("#relations-summary")).to_contain_text("集計保留")
    expect(page.locator("#work-warnings")).to_contain_text("循環")
    expect(page.locator("#work-warnings")).to_contain_text("書式")
    # A second root, old standalone issue, missing parent or cycle cannot create a new tree.
    unlinked = page.locator("#unlinked-issues")
    expect(unlinked).to_contain_text("目的")
    for number in (109, 110, 119, 111, 91, 92, 118):
        expect(tree.locator(f'[data-purpose-issue="{number}"]')).to_have_count(0)
        expect(unlinked.locator(f'a[href$="/issues/{number}"]')).to_contain_text(f"Task {number}")
        expect(purpose_warning(number)).to_contain_text("目的")
        expect(task_card(number)).to_have_count(0)
    # Unknown, completed, not planned, blocked, malformed, missing parent/own purpose and a cycle.
    for number, origin in ((111, 999), (112, 80), (113, 81), (114, 120), (115, 93),
                           (116, 121), (117, 117), (118, 91)):
        check_warning(number, origin)
        expect(task_card(number)).to_have_count(0)
    mode = "empty"
    page.locator("#refresh").click()
    expect(page.locator("#relations")).to_be_hidden()
    expect(page.locator("#relation-items")).to_be_empty()
    expect(tree.locator("[data-purpose-issue]")).to_have_count(0)
    expect(unlinked.locator("a")).to_have_count(0)
    before_jump = len(closed_queries)
    page.goto(base + "status/ja/#purpose-103")
    expect(page.locator("#missing-purpose")).to_contain_text("確認できません")
    expect(page.locator("#missing-purpose a")).to_have_attribute("href", f"https://github.com/{repo}/issues/103")
    expect(toggle).not_to_be_checked()
    assert len(closed_queries) == before_jump
    page.locator("#all-goals").press("Enter")
    expect(page.locator("#purposes")).to_be_hidden()

    # The README targets a section that is hidden until issues arrive.
    mode = "purpose"
    page.goto("about:blank")
    page.goto(base + "status/ja/#purposes")
    expect(root.locator("#purpose-247")).to_be_visible()
    expect(page.locator("#purpose-title")).to_be_in_viewport()
    expect(page.locator("header a[href$='/issues/247']")).to_have_count(1)
    page.evaluate("scrollTo(0, 0)")
    page.locator("#refresh").evaluate("button => button.click()")
    expect(page.locator("#refresh")).to_be_enabled()
    assert page.evaluate("scrollY") == 0
