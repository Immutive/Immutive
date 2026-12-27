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
                    labels=[{"name": label} for label in ("area-StructuralView", "ready", *labels)])

    tasks = [task(51, "priority-A", "release-StructuralView-1.1.0"), task(52, "priority-S"),
             task(53, "priority-S", "in-progress"), task(54, "priority-S", "blocked"),
             task(55, "priority-S", "decision"), task(56, "priority-S", "incident"), task(57)]
    merged = dict(number=42, title="在庫の診断を統合", state="closed", body="", labels=[],
                  html_url=f"https://github.com/{repo}/pull/42", created_at=when, updated_at=when,
                  closed_at=when, pull_request={"merged_at": when})
    old = dict(id=12, name="Product checks", event="push", head_branch="main", head_sha="a" * 40,
               html_url=f"https://github.com/{repo}/actions/runs/12", status="completed",
               conclusion="success", created_at=when, updated_at=when)
    limited = False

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
            if "is:pr" in query:
                rows = [] if "is:open" in query else [merged]
            elif "is:open" in query:
                assert "status:" not in query
                rows = [decision, *tasks]
            else:
                rows = [decision]
            data = dict(total_count=151 if merged in rows else len(rows), incomplete_results=False, items=rows)
        elif url.path == prefix + "/git/ref/heads/main":
            data = {"object": {"sha": "b" * 40}}
        elif url.path == prefix + "/actions/runs":
            if limited:
                return route.fulfill(status=429, headers={**headers, "Retry-After": "120"}, json={})
            data = dict(total_count=1, workflow_runs=[old])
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
    expect(page.locator("#started")).to_have_text("1")
    expect(page.locator("#tasks .entry")).to_have_count(3)
    for index, number in enumerate((53, 52, 51)):
        expect(page.locator("#tasks .entry").nth(index)).to_contain_text(f"Task {number}")
    expect(page.locator('#versions a[href*="release-StructuralView-1.1.0"]')).to_have_count(1)
    expect(page.locator("#pulls")).to_have_text("0")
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
        expect(changes).to_have_js_property("href", merged["html_url"])
