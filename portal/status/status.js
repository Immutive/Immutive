"use strict";

(() => {
  const repo = "Immutive/Immutive";
  const web = "https://github.com/" + repo;
  const api = "https://api.github.com";
  const products = ["StructuralView", "Invariants", "ValueCollections", "Immutability"];
  const byId = id => document.getElementById(id);
  const minute = 60000;
  const clock = new Intl.DateTimeFormat("ja-JP", {
    timeZone: "Asia/Tokyo", month: "numeric", day: "numeric", hour: "2-digit", minute: "2-digit"
  });
  const time = date => clock.format(new Date(date));
  const key = "immutive.status.last";
  const visit = Date.now();
  let saved = true;
  function readVisit() {
    try {
      const n = Number(localStorage.getItem(key));
      return Number.isSafeInteger(n) && n > 0 && n <= Date.now() ? n : 0;
    } catch {
      saved = false;
      return 0;
    }
  }
  // A refresh, including a manual one, never moves the comparison point of this page.
  const previous = readVisit();
  let recorded = false;
  function remember() {
    if (recorded || document.hidden) return;
    try {
      if (readVisit() < visit) localStorage.setItem(key, String(visit));
      recorded = true;
    } catch {
      saved = false;
    }
  }

  function el(name, text, cls) {
    const node = document.createElement(name);
    if (text != null) node.textContent = text;
    if (cls) node.className = cls;
    return node;
  }
  const note = (text, warn = false) => el("p", text, warn ? "note problem" : "note");
  function link(path, label, cls) {
    const a = el("a", label, cls);
    a.href = web + path;
    return a;
  }
  function entry(path, title, badge, tone, detail, fields = []) {
    const a = link(path, null, "entry");
    const copy = el("span", title, "copy");
    for (const [name, value] of fields) {
      const line = el("span", null, "work-info");
      line.append(el("strong", name), "　", value);
      copy.append(line);
    }
    if (detail) copy.append(el("span", detail, "stamp"));
    a.append(el("span", badge, "tag " + tone), copy);
    return a;
  }
  function rows(target, items, count = 5) {
    const box = byId(target);
    const expanded = box.querySelector("details")?.open;
    const first = items.slice(0, count);
    if (items.length > count) {
      const more = el("details");
      more.open = !!expanded;
      more.append(el("summary", "残り " + (items.length - count) + " 件"), ...items.slice(count));
      first.push(more);
    }
    box.replaceChildren(...first);
  }

  // Keep each last good response independent. A failed request never means an empty list.
  const sources = {};
  const retry = {};
  function search(terms, limit = 100) {
    const q = ("repo:" + repo + " " + terms).trim();
    return api + "/search/issues?" + new URLSearchParams({
      q, sort: "updated", order: "desc", per_page: limit, advanced_search: "true"
    });
  }
  function searchResult(data) {
    if (!Number.isInteger(data.total_count) || !Array.isArray(data.items) ||
        !data.items.every(i => Number.isSafeInteger(i.number) && typeof i.title === "string" &&
          Array.isArray(i.labels) && Number.isFinite(Date.parse(i.updated_at)))) throw Error("items");
    return data;
  }
  function source(name, url, interval, parse) {
    const bucket = url.startsWith(api + "/search") ? "search" : url.startsWith(api) ? "core" : "site";
    sources[name] = {url, interval, parse, bucket, next: 0};
  }
  // GitHub can require a type qualifier. Only publish a combined sample when both reads succeed.
  source("open", search("is:issue is:open"), 1, searchResult);
  sources.open.pulls = search("is:pr is:open");
  source("history", search("is:issue", 50), 1, searchResult);
  sources.history.pulls = search("is:pr", 50);
  source("main", api + "/repos/" + repo + "/git/ref/heads/main", 3, data => {
    if (!/^[0-9a-f]{40,64}$/.test(data.object?.sha)) throw Error("ref");
    return data.object.sha;
  });
  source("actions", api + "/repos/" + repo + "/actions/runs?per_page=40", 3, data => {
    if (!Array.isArray(data.workflow_runs) || !data.workflow_runs.every(run =>
      Number.isSafeInteger(run.id) && typeof run.head_sha === "string" &&
      Number.isFinite(Date.parse(run.updated_at)))) throw Error("runs");
    return data.workflow_runs;
  });
  // Search results omit the head SHA. One shared, slower sample avoids polling each PR.
  const heads = {bucket: "core", next: 0,
    url: api + "/repos/" + repo + "/pulls?state=open&sort=updated&direction=desc&per_page=100",
    parse: data => {
      if (!Array.isArray(data)) throw Error("pulls");
      return new Map(data.filter(p => p.state === "open" && Number.isSafeInteger(p.number) &&
        /^[0-9a-f]{40,64}$/.test(p.head?.sha)).map(p => [p.number, {sha: p.head.sha, updated: p.updated_at}]));
    }};
  for (const product of products) {
    source(product, "../../" + product + "/versions.json", 10, data => {
      if (data.latest === null) return "安定版なし";
      if (typeof data.latest !== "string" || !data.latest) throw Error("version");
      return data.latest;
    });
  }

  async function request(s, url) {
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 10000);
    try {
      if (retry[s.bucket] > Date.now()) throw Error("paused");
      const result = await fetch(url, {credentials: "omit", referrerPolicy: "no-referrer",
        cache: "no-store", signal: controller.signal});
      if (result.status === 429 || result.status === 403 ||
          result.headers.get("x-ratelimit-remaining") === "0") {
        const wait = Number(result.headers.get("retry-after"));
        const reset = Number(result.headers.get("x-ratelimit-reset"));
        retry[s.bucket] = Math.max(Date.now() + Math.max(wait || 0, 60) * 1000, (reset || 0) * 1000);
      }
      if (!result.ok) throw Error("http");
      return s.parse(await result.json());
    } finally {
      clearTimeout(timeout);
    }
  }
  async function sample(s) {
    const first = await request(s, s.url);
    if (!s.pulls) return first;
    const second = await request(s, s.pulls);
    const merged = first.items.concat(second.items).sort((a, b) =>
      Date.parse(b.updated_at) - Date.parse(a.updated_at) || b.number - a.number);
    return {total_count: first.total_count + second.total_count,
      incomplete_results: first.incomplete_results || second.incomplete_results,
      items: s === sources.history ? merged.slice(0, 50) : merged};
  }
  async function load(s) {
    try {
      s.value = await sample(s);
      s.at = Date.now();
      s.failed = false;
    } catch {
      s.failed = true;
    }
  }
  const limited = s => s.value && (s.value.incomplete_results || s.value.total_count > s.value.items.length);
  const items = s => s.value?.items || [];
  const label = (item, name) => item.labels.some(l => l.name === name);
  const level = item => item.labels.find(l => /^priority-[SABC]$/.test(l.name))?.name.slice(-1);
  // Only the opening paragraph is current. Never infer state from the issue text.
  function workFields(body, preferred) {
    if (typeof body !== "string") return [];
    const lines = body.trimStart().split(/\r?\n/, 6);
    const end = lines.findIndex(line => !line.trim());
    if ((end !== 3 && end !== 4) || end === lines.length - 1) return [];
    const fields = lines.slice(0, end).map(line =>
      /^\*\*([^*]+)\*\*[ \t　]+(\S.*)$/.exec(line.trimEnd())?.slice(1));
    const [summary, current, next, extra] = fields;
    if (summary?.[0] !== "概要" || current?.[0] !== "現状" || next?.[0] !== "次の作業" ||
        (end === 4 && !["判断事項", "再開条件"].includes(extra?.[0]))) return [];
    const result = [current, extra && extra[0] === preferred ? extra : next];
    const counts = acceptance(body);
    if (counts) result.push(["受入チェック", counts]);
    return result;
  }
  // Read only top-level checkboxes in a single explicit section. A reproduction
  // before that section can contain both example headings and checkboxes.
  function acceptance(body) {
    let fence = "", section = false, found = false, done = 0, total = 0;
    for (const line of body.split(/\r?\n/)) {
      if (fence) {
        const closer = /^[ \t]*(`{3,}|~{3,})[ \t]*$/.exec(line);
        if (closer?.[1].startsWith(fence)) fence = "";
        continue;
      }
      const opening = /^[ \t]*(`{3,}|~{3,})/.exec(line);
      if (opening) {
        fence = opening[1];
        continue;
      }
      if (/<details\b|<!--/i.test(line)) break;
      if (/^## 受入条件[ \t]*$/.test(line)) {
        if (found) return;
        found = section = true;
      } else if (/^[ \t]*#{1,6}[ \t]/.test(line)) {
        section = false;
      } else if (section) {
        const check = /^- \[([ xX])\][ \t]+\S/.exec(line);
        if (check) {
          total++;
          if (check[1] !== " ") done++;
        }
      }
    }
    if (total) return done + " / " + total + " 件を確認済み";
  }
  function prInfo(body) {
    const result = {issues: [], fields: []};
    if (typeof body !== "string") return result;
    const lines = body.split(/\r?\n/);
    let i = lines.findIndex(line => line.trim());
    if (i < 0) return result;

    // Only complete local reference lines at the top can associate issues.
    const refs = new Set();
    while (/^(Refs|Closes)[ \t]+/i.test(lines[i])) {
      const parts = lines[i++].trimEnd().split(/[,、·・/]/);
      for (const [index, part] of parts.entries()) {
        const match = /^(?:(Refs|Closes)[ \t]+)?#([1-9]\d*)$/i.exec(part.trim());
        if (!match || (!index && !match[1]) || !Number.isSafeInteger(+match[2])) return result;
        refs.add(+match[2]);
        if (refs.size > 50) return result;
      }
    }
    if (refs.size && lines[i]?.trim()) return result;
    result.issues = [...refs];
    while (i < lines.length && !lines[i].trim()) i++;

    const plain = text => /^\S/.test(text) && !/[<>`\[\]\u200b-\u200f\ufeff]|\*\*|~~/.test(text) &&
      !/^(?:#{1,6}\s|[>*+-]\s|AI-|Evidence\b|Remaining\b|Refs\s|Closes\s)/i.test(text);
    if (lines[i]?.trimEnd() === "## 利用者にとっての変更") {
      i++;
      while (i < lines.length && !lines[i].trim()) i++;
      const line = lines[i]?.trimEnd();
      if (line && plain(line) && !lines[i + 1]?.trim()) result.fields = [["利用者への効果", line]];
      return result;
    }

    const names = ["変更概要", "利用者への効果", "検証結果", "残る課題"];
    const fields = names.map((name, j) => {
      const match = /^\*\*([^*]+)\*\*[ \t　]+(\S.*)$/.exec(lines[i + j]?.trimEnd());
      if (match?.[1] === name && plain(match[2])) return [name, match[2]];
    });
    if (fields.every(Boolean) && !lines[i + 4]?.trim() && i + 5 < lines.length) result.fields = fields;
    return result;
  }

  const descriptions = {success:"成功", failure:"失敗", cancelled:"取消", skipped:"省略",
    in_progress:"実行中", queued:"待機", pending:"保留", waiting:"待機", timed_out:"時間超過",
    action_required:"要対応", startup_failure:"起動失敗", neutral:"中立", stale:"失効"};
  function prChecks(item) {
    const {open, actions} = sources;
    const head = heads.value?.get(item.number);
    const box = el("div", null, "pr-checks");
    const checks = link("/pull/" + item.number + "/checks", "CI 未確認 ↗");
    box.append(checks);
    if (open.failed || heads.failed || actions.failed || !head || !actions.value ||
        head.updated !== item.updated_at || Date.parse(item.updated_at) > actions.at) return box;
    const latest = new Map();
    for (const run of actions.value) {
      if (run.event !== "pull_request" || run.head_sha !== head.sha ||
          !Number.isSafeInteger(run.workflow_id) || !Number.isSafeInteger(run.run_number)) continue;
      const pulls = run.pull_requests;
      if (Array.isArray(pulls) && pulls.length && pulls.every(p => Number.isSafeInteger(p?.number) &&
          p.number !== item.number)) continue;
      // An unlinked newer run must not expose an older success on the same commit.
      const old = latest.get(run.workflow_id);
      if (!old || run.run_number > old.run_number ||
          (run.id === old.id && run.run_attempt > old.run_attempt)) latest.set(run.workflow_id, run);
    }
    const confirmed = [...latest.values()].filter(run => Array.isArray(run.pull_requests) &&
      run.pull_requests.some(p => p?.number === item.number && (!p.head?.sha || p.head.sha === head.sha)));
    if (!confirmed.length) return box;
    checks.textContent = "CI " + head.sha.slice(0, 8) + " ↗";
    box.append(el("span", "先端 " + time(heads.at) + " · 実行 " + time(actions.at), "stamp"));
    for (const run of confirmed) {
      const state = run.status === "completed" ? run.conclusion : run.status;
      const tone = state === "success" ? "good" :
        ["failure", "timed_out", "startup_failure"].includes(state) ? "bad" : "wait";
      const row = link("/actions/runs/" + run.id, null, "check");
      row.append(el("span", descriptions[state] || "未確認", "tag " + tone), run.name);
      box.append(row);
    }
    return box;
  }

  function itemLink(item, badge, tone = "", preferred, related) {
    const pr = item.pull_request;
    const kind = pr?.merged_at ? "統合" : item.state === "closed" ? "終了" : pr ? "PR" : "Issue";
    const path = (pr ? "/pull/" : "/issues/") + item.number;
    const info = pr ? prInfo(item.body) : null;
    const primary = entry(path, item.title, badge || kind, badge ? tone : pr?.merged_at ? "good" : "dim",
      "#" + item.number + "　" + time(item.updated_at) + " 更新",
      info ? info.fields : preferred ? workFields(item.body, preferred) : []);
    const refs = info ? info.issues.map(n => link("/issues/" + n, "Issue #" + n)) :
      (related?.get(item.number) || []).map(p => link("/pull/" + p.number, "PR #" + p.number));
    const showChecks = pr && related;
    if (!refs.length && !showChecks) return primary;
    const group = el("article", null, "linked");
    group.append(primary);
    if (refs.length) {
      const links = el("div", null, "crosslinks");
      links.append("関連", ...refs);
      group.append(links);
    }
    if (showChecks) group.append(prChecks(item));
    return group;
  }
  function metric(id, data, value, urgent = false) {
    const field = byId(id);
    field.textContent = !data.value || data.failed ? "—" : value + (limited(data) ? "+" : "");
    field.classList.toggle("urgent", urgent && value > 0);
  }

  function work() {
    const {open} = sources;
    const all = items(open);
    const issues = all.filter(i => !i.pull_request);
    const prs = all.filter(i => i.pull_request);
    // Prefer the open listing over an older copy in the timeline.
    const related = new Map();
    const byNumber = new Map([...items(sources.history), ...prs].filter(i => i.pull_request)
      .map(i => [i.number, i]));
    for (const pr of byNumber.values()) {
      for (const number of prInfo(pr.body).issues) {
        if (!related.has(number)) related.set(number, []);
        related.get(number).push(pr);
      }
    }
    const decisions = issues.filter(i => label(i, "decision"));
    const external = issues.filter(i => label(i, "blocked"));
    metric("decide", open, decisions.length, true);
    metric("blocked", open, external.length);
    metric("pulls", open, prs.length);
    const available = issues.filter(i => !["blocked","decision"].some(l => label(i,l)));
    const active = available.filter(i => label(i, "in-progress"));
    metric("started", open, active.length);
    const alerts = [];
    for (const [name, text, tone, field] of [["incident","重大障害","bad","次の作業"],
                                            ["decision","判断待ち","wait","判断事項"],
                                            ["blocked","外部待ち","dim","再開条件"]]) {
      for (const item of issues.filter(i => label(i, name))) alerts.push(itemLink(item, text, tone, field, related));
    }
    if (open.failed) alerts.unshift(note("判断・待ち状況を取得できません。" +
      (open.at ? time(open.at) + " 時点の記録です。" : ""), true));
    rows("attention", alerts);
    const tasks = [];
    const ready = available.filter(i => label(i, "ready") && !label(i, "in-progress") &&
      !label(i, "incident") && level(i) && i.labels.some(l => /^area-.+/.test(l.name)))
      .sort((a,b) => "SABC".indexOf(level(a)) - "SABC".indexOf(level(b)));
    metric("ready", open, ready.length);
    if (open.failed) tasks.push(note("作業一覧を取得できません。" + (open.at ? time(open.at) + " 時点" : ""), true));
    tasks.push(...prs.map(i => itemLink(i, i.draft ? "下書き" : "PR", "", null, related)),
      ...active.map(i => itemLink(i, "作業中", "", "次の作業", related)),
      ...ready.map(i => itemLink(i, "候補 " + level(i), "dim", "次の作業", related)));
    if (!tasks.length) tasks.push(note("取得範囲に作業中の項目・着手候補はありません。"));
    rows("tasks", tasks);
    const other = available.filter(i => !label(i, "incident") && !active.includes(i) && !ready.includes(i));
    byId("backlog").hidden = !other.length;
    rows("other-issues", other.map(i => itemLink(i, level(i) || "Issue", "dim", "再開条件", related)));
    const versions = byId("versions");
    versions.replaceChildren();
    for (const name of products) {
      const product = sources[name];
      const area = "area-" + name;
      const count = issues.filter(i => label(i, area)).length;
      const row = el("div", null, "line");
      row.append(link("/issues?q=is%3Aopen+is%3Aissue+label%3A" + area, name),
        el("span", product.value ?? "未確認"),
        note((open.failed ? "件数未確認" : "未完了 " + count + (limited(open) ? "件以上" : "件")) +
          (product.failed ? " · 版の取得に失敗" : ""), product.failed));
      versions.append(row);
      const prefix = "release-" + name + "-";
      const targets = new Set(issues.flatMap(i => i.labels.map(l => l.name)).filter(l => l.startsWith(prefix)));
      for (const target of [...targets].sort()) {
        versions.append(link("/issues?q=is%3Aissue+label%3A" + encodeURIComponent(target),
          name + " " + target.slice(prefix.length) + " の受入状況 ↗"));
      }
    }
  }

  let kind = "all";
  function timeline() {
    const {history} = sources;
    const recent = items(history);
    const visible = recent.filter(i => kind === "all" || (kind === "merged" ? i.pull_request?.merged_at : !i.pull_request));
    const events = visible.map(i => itemLink(i));
    if (!events.length) events.push(note(history.failed ? "履歴を取得できません。" : "該当する履歴はありません。"));
    rows("events", events, 8);
    byId("extent").textContent = history.value ?
      time(history.at) + " 時点 · 最近の " + recent.length + " 件を更新順に表示" : "未取得";
    const changed = recent.filter(i => Date.parse(i.updated_at) >= previous);
    const truncated = previous > 0 && limited(history) && (!recent.length || changed.length === recent.length);
    const incomplete = history.failed || history.value?.incomplete_results;
    const delta = [];
    if (!incomplete) remember();
    if (incomplete || truncated) {
      delta.push(note(incomplete ? "差分を確認できません。前回の基準を維持します。" :
        "変更が多いため直近50件を表示します。これより前の更新は GitHub で確認できます。", true),
        link("/issues?q=sort%3Aupdated-desc", "GitHub で履歴を確認 ↗", "button"));
    }
    if (!saved) delta.push(note("このブラウザーでは閲覧時刻を保存できません。", true));
    const total = history.value ? (incomplete ? "取得分 " : "") + changed.length + " 件" +
      (truncated ? "以上" : "") : "未確認";
    byId("baseline").textContent = previous ? time(previous) + " 以降 · " + total :
      saved && recorded ? "初回の閲覧です。次回から変更を比較します。" : "比較できる前回の記録がありません。";
    if (previous) {
      delta.push(...changed.map(i => itemLink(i)));
      if (!delta.length) delta.push(note("新しい変更はありません。"));
    }
    rows("difference", delta, 3);
    const decisions = recent.filter(i => /^(?:#{1,6}\s+|\*\*)(?:採否|設計判断|採用理由|決定事項)/m.test(i.body || ""));
    const selected = decisions.slice(0, 3).map(i => itemLink(i, i.pull_request ? "PR" : "Issue"));
    if (selected.length) selected.unshift(el("h3", "最近の採否・判断へのリンク"));
    byId("recent-decisions").replaceChildren(...selected);
  }
  function ci() {
    const {main, actions} = sources;
    const commit = main.value;
    const deployed = document.body.dataset.revision;
    const runList = actions.value || [];
    const result = [];
    const revision = (name, sha) => sha ? link("/commit/" + sha, name + " " + sha.slice(0,8)) :
      el("span", name + " 未確認");
    const line = el("div", null, "line");
    line.append(revision("main", commit), revision("この画面", deployed));
    result.push(line);
    if (main.failed || actions.failed) {
      result.push(note("最新の CI または main を取得できません。現在の状態は未確認です。", true));
    } else if (commit !== deployed) {
      result.push(note("この画面の生成元と main が異なります。配信対象外の変更もあります。"));
    }
    if (actions.at) result.push(note("Actions " + time(actions.at) + " 時点 · 直近 " + runList.length + " 実行から表示"));
    const latest = new Map();
    const newestPush = runList.find(r => r.event === "push" && r.head_branch === "main");
    for (const run of runList) {
      if (run.event === "push" && run.head_branch === "main" && run.head_sha === commit) {
        if (!latest.has(run.name)) latest.set(run.name, run);
      }
    }
    function runRow(run) {
      const state = run.conclusion || run.status;
      const tone = state === "success" ? "good" : ["failure","timed_out","startup_failure"].includes(state) ?
        "bad" : ["skipped","cancelled","neutral"].includes(state) ? "dim" : "wait";
      return entry("/actions/runs/" + run.id, run.name, descriptions[state] || "未確認",
        tone, run.head_branch + " · " + run.head_sha.slice(0,8) + " · " + time(run.updated_at));
    }
    if (!actions.failed && !main.failed && newestPush?.head_sha === commit && latest.size) {
      result.push(...Array.from(latest.values(), runRow));
    }
    else result.push(note("main 先端の push 検査は未確認です。"));
    const pending = runList.filter(run => run.status !== "completed" && ![...latest.values()].includes(run));
    if (pending.length && !actions.failed && !main.failed) {
      result.push(el("h3", "そのほかの進行中の検査"), ...pending.slice(0,5).map(runRow));
    }
    const failures = runList.filter(r => r.event === "pull_request" &&
      ["failure", "timed_out", "startup_failure"].includes(r.conclusion));
    if (!actions.failed && failures.length) {
      const detail = el("details");
      detail.append(el("summary", "PR の失敗履歴（解消済みを含む）"), ...failures.slice(0, 5).map(runRow));
      result.push(detail);
    }
    byId("runs").replaceChildren(...result);
  }
  function draw() {
    const focus = document.activeElement;
    const restore = focus?.matches("main a") && [focus.closest("section")?.id, focus.href];
    work();
    timeline();
    ci();
    if (restore && !focus.isConnected && restore[0]) {
      const replacement = Array.from(byId(restore[0]).querySelectorAll("a")).find(a => a.href === restore[1]);
      replacement?.focus({preventScroll: true});
    }
    const errors = [];
    const {open, history} = sources;
    if (open.failed || limited(open)) {
      errors.push("作業一覧は一部または未確認です。＋は取得分の下限です。");
    }
    if (history.failed || history.value?.incomplete_results) errors.push("最新の履歴は未確認です。");
    const until = Math.max(0, ...Object.values(retry));
    if (until > Date.now()) errors.push("API の利用制限のため " + time(until) + " 以降に再試行します。");
    byId("notice").textContent = errors.join(" ");
    const failed = Object.values(sources).some(s => s.failed);
    const fresh = byId("fresh");
    fresh.textContent = (failed || errors.length ? "一部未確認" : "最終確認") + "　" + time(Date.now()) + " JST";
    fresh.style.color = failed || errors.length ? "var(--warning)" : "var(--success)";
  }
  let busy = false;
  let timer;
  async function update(force = false) {
    if (busy || document.hidden) return;
    clearTimeout(timer);
    busy = true;
    const refresh = byId("refresh");
    refresh.disabled = true;
    const queue = Object.values(sources).filter(s => force || Date.now() >= s.next);
    try {
      if (queue.length) {
        byId("fresh").textContent = "GitHub を確認中";
        // The site files don't consume GitHub REST API quota.
        const versions = Promise.all(queue.filter(s => s.bucket === "site").map(load));
        for (const s of queue.filter(s => s.bucket !== "site")) await load(s);
        if (!sources.open.failed && items(sources.open).some(i => i.pull_request) &&
            (force || Date.now() >= heads.next)) {
          await load(heads);
          heads.next = Date.now() + 6 * minute;
        }
        await versions;
        const finished = Date.now();
        for (const s of queue) s.next = finished + s.interval * minute;
        draw();
      }
    } finally {
      busy = false;
      refresh.disabled = false;
      const next = Math.min(...Object.values(sources).map(s => Math.max(s.next, retry[s.bucket] || 0)));
      if (!document.hidden) timer = setTimeout(update, Math.max(1000, next - Date.now()));
    }
  }
  document.querySelectorAll("[data-kind]").forEach(button => {
    button.addEventListener("click", () => {
      kind = button.dataset.kind;
      document.querySelectorAll("[data-kind]").forEach(b => b.setAttribute("aria-pressed", String(b === button)));
      if (sources.history.value) timeline();
    });
  });
  byId("refresh").addEventListener("click", () => update(true));
  document.addEventListener("visibilitychange", () => {
    if (document.hidden) clearTimeout(timer);
    else update();
  });
  update();
})();
