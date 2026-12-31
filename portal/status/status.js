"use strict";

(() => {
  const repo = "Immutive/Immutive";
  const web = "https://github.com/" + repo;
  const api = "https://api.github.com";
  const listing = document.getElementById("products").dataset;
  const products = listing.products.split(" ");
  const development = JSON.parse(listing.development);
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
  const prContext = ["変更の背景", "妥当性の根拠"];
  function entry(path, title, badge, tone, detail, fields = []) {
    const a = link(path, null, "entry");
    const copy = el("span", title, "copy");
    for (const [name, value] of fields) {
      const line = el("span", null, "work-info");
      if (prContext.includes(name)) line.classList.add("pr-context");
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
      more.id = target + "-more";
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
    if (!Number.isSafeInteger(data.total_count) || data.total_count < 0 || !Array.isArray(data.items) ||
        data.total_count < data.items.length || typeof data.incomplete_results !== "boolean" ||
        new Set(data.items.map(i => i.number)).size !== data.items.length ||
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
  // Browsing closed issues must not change eligibility or trigger a default read.
  const archive = {url: search("is:issue is:closed"), parse: searchResult, bucket: "search", interval: 5, next: 0};
  const includeClosed = byId("include-closed");
  const purposeRoot = 247;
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
    // A rarely edited ancestor can be on a later page. GitHub Search exposes
    // at most 1,000 matches. Do not infer a complete tree if the sample moved.
    if (s === sources.open || s === archive) {
      const seen = new Set(first.items.map(item => item.number));
      for (let page = 2; page <= 10 && !first.incomplete_results &&
           seen.size === (page - 1) * 100 && seen.size < first.total_count; page++) {
        const more = await request(s, s.url + "&page=" + page);
        if (more.incomplete_results || more.total_count !== first.total_count ||
            more.items.some(item => seen.has(item.number)) || seen.size + more.items.length > first.total_count) {
          first.incomplete_results = true;
          break;
        }
        for (const item of more.items) seen.add(item.number);
        first.items.push(...more.items);
      }
    }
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
  const states = ["ready", "in-progress", "blocked", "decision", "incident"];
  const statusLabels = item => states.filter(name => label(item, name));
  const stale = source => source.value && (source.failed || Date.now() - source.at > 3 * source.interval * minute);
  const complete = source => !!source.value && !limited(source) && !stale(source);
  const priorityOrder = (a, b) => ("SABC".indexOf(level(a)) + 1 || 5) -
    ("SABC".indexOf(level(b)) + 1 || 5) || a.number - b.number;
  function concerns(item, graph) {
    const relation = graph.get(item.number);
    const problems = [];
    const statuses = statusLabels(item);
    if (item.number === purposeRoot && (label(item, "ready") || label(item, "in-progress"))) {
      problems.push("理念は作業対象にできません");
    }
    if (statuses.length > 1) problems.push("状態ラベルの競合: " + statuses.join(" / "));
    if (relation.invalid) problems.push("関係欄の書式を確認してください");
    if (relation.cycle) problems.push("親子または先行の関係が循環しています");
    if (relation.hold && (label(item, "ready") || label(item, "in-progress"))) problems.push(relation.hold);
    if (label(item, "ready")) {
      if (hasOpenChild(relation, graph)) problems.push("未完了の子があるため親を着手候補から除外しました");
      for (const n of relation.blockedBy) {
        const state = relationState(graph.get(n));
        if (state !== "完了") problems.push("先行 #" + n + " は" + state + "です");
      }
      const priorities = item.labels.filter(l => /^priority-[SABC]$/.test(l.name));
      if (priorities.length !== 1) problems.push(priorities.length ? "優先度が複数あります" : "優先度がありません");
      if (!item.labels.some(l => /^area-.+/.test(l.name))) problems.push("担当分野がありません");
    }
    return problems;
  }
  // A single explicit section is authoritative. A broken declaration contributes no edges.
  function issueRelations(body, number) {
    const refs = new Map();
    let inside = false, found = false, fence = "", comment = false, details = 0;
    for (const line of (typeof body === "string" ? body : "").split(/\r?\n/)) {
      if (fence) {
        if (line.trim().startsWith(fence) && /^(`+|~+)$/.test(line.trim())) fence = "";
        continue;
      }
      const opening = !comment && /^\s*(`{3,}|~{3,})/.exec(line);
      if (opening) {
        fence = opening[1];
        continue;
      }
      if (comment || line.includes("<!--")) {
        if (inside && !comment && !line.trimStart().startsWith("<!--")) return null;
        if (line.includes("-->") || !comment) comment = line.lastIndexOf("<!--") > line.lastIndexOf("-->");
        continue;
      }
      if (details || /<details\b/i.test(line)) {
        if (inside && !details && !/^\s*<details\b/i.test(line)) return null;
        for (const match of line.matchAll(/<(\/?)details\b/gi)) details += match[1] ? -1 : 1;
        continue;
      }
      if (/^## 関係[ \t]*$/.test(line)) {
        if (found) return null;
        found = inside = true;
      } else if (/^#{1,6}[ \t]/.test(line)) {
        inside = false;
      } else if (inside && line.trim()) {
        const match = /^- (親|先行|関連)((?:[ \t]+#[1-9]\d*)+)[ \t]*$/.exec(line);
        if (!match || refs.has(match[1])) return null;
        const ids = match[2].trim().split(/\s+/).map(id => Number(id.slice(1)));
        if (ids.length > 50 || !ids.every(Number.isSafeInteger) || ids.includes(number) ||
            (match[1] === "親" && ids.length !== 1) || new Set(ids).size !== ids.length) return null;
        refs.set(match[1], ids);
      }
    }
    return refs;
  }

  // Historical issues without a structured summary carry the outcome first.
  function issuePurpose(body) {
    if (typeof body !== "string") return "";
    const paragraphs = body.trimStart().split(/\r?\n[ \t]*\r?\n/, 3);
    const outcome = paragraphs[openingFields(body) ? 1 : 0];
    if (!outcome || outcome.includes("<!--")) return "";
    return /^\*\*目的\*\*[ \t　]+(\S.*)$/.exec(outcome.trimEnd())?.[1] || "";
  }

  function purposeHold(id, graph) {
    // Only "親" conveys purpose. Prerequisites and references have separate rules.
    while (id) {
      const node = graph.get(id);
      const which = "目的 #" + id;
      if (node.state !== "open") return which + " は" + relationState(node) + "です";
      if (node.invalid) return which + " の関係欄に不備があります";
      if (node.cycle) return which + " の関係が循環しています";
      if (!node.purpose) return which + " が未記載です";
      if (label(node.item, "decision")) return which + " は判断待ちです";
      if (label(node.item, "blocked")) return which + " は外部待ちです";
      if (id === purposeRoot) return node.parent ? which + " は理念のため親を指定できません" : "";
      if (!node.parent) return which + " の親が未指定です";
      id = node.parent;
    }
    return "";
  }

  function issueGraph(openItems, historyItems) {
    const graph = new Map();
    function node(number) {
      if (!graph.has(number)) graph.set(number, {parent: null, children: [], blockedBy: [],
        blocks: [], related: [], invalid: false, cycle: false, state: "unknown", item: null});
      return graph.get(number);
    }
    // The open sample wins over historical copies. Absence does not prove closure.
    for (const item of historyItems) {
      if (!item.pull_request && item.state === "closed") Object.assign(node(item.number), {item, state: "closed"});
    }
    for (const item of openItems) {
      if (!item.pull_request) Object.assign(node(item.number), {item, state: "open"});
    }
    for (const [id, source] of graph) {
      if (!source.item) continue;
      source.purpose = issuePurpose(source.item.body);
      const refs = issueRelations(source.item.body, id);
      if (!refs) {
        source.invalid = true;
        continue;
      }
      source.parent = refs.get("親")?.[0] ?? null;
      if (source.parent) node(source.parent).children.push(id);
      source.blockedBy = refs.get("先行") || [];
      for (const target of source.blockedBy) node(target).blocks.push(id);
      for (const target of refs.get("関連") || []) {
        if (!source.related.includes(target)) {
          source.related.push(target);
          node(target).related.push(id);
        }
      }
    }
    // Completion depends on children and prerequisites, never on informational links.
    for (const [start, source] of graph) {
      const seen = new Set();
      function reachesStart(id) {
        if (seen.has(id)) return false;
        seen.add(id);
        const next = graph.get(id);
        const returns = target => target === start || reachesStart(target);
        return next.children.some(returns) || next.blockedBy.some(returns);
      }
      if (source.item) source.cycle = reachesStart(start);
    }
    for (const [id, node] of graph) {
      if (node.state === "open") node.hold = purposeHold(id, graph);
    }
    return graph;
  }

  // Only the opening paragraph is current. Never infer state from the issue text.
  function openingFields(body) {
    if (typeof body !== "string") return;
    const lines = body.trimStart().split(/\r?\n/, 6);
    const end = lines.findIndex(line => !line.trim());
    if ((end !== 3 && end !== 4) || end === lines.length - 1) return;
    const fields = lines.slice(0, end).map(line =>
      /^\*\*([^*]+)\*\*[ \t　]+(\S.*)$/.exec(line.trimEnd())?.slice(1));
    const [summary, current, next, extra] = fields;
    if (summary?.[0] !== "概要" || current?.[0] !== "現状" || next?.[0] !== "次の作業" ||
        (end === 4 && !["判断事項", "再開条件"].includes(extra?.[0]))) return;
    return fields;
  }
  function workFields(body, preferred) {
    const fields = openingFields(body);
    if (!fields) return [];
    const [, current, next, extra] = fields;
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

    function block(start, names) {
      const end = start + names.length;
      if (end + 1 >= lines.length || lines[end].trim()) return [];
      const fields = names.map((name, j) => {
        const match = /^\*\*([^*]+)\*\*[ \t　]+(\S.*)$/.exec(lines[start + j].trimEnd());
        if (match?.[1] === name && plain(match[2])) return [name, match[2]];
      });
      return fields.every(Boolean) ? fields : [];
    }
    // Keep the original paragraph readable even if the new one is incomplete.
    result.fields = block(i, ["変更概要", "利用者への効果", "検証結果", "残る課題"]);
    if (result.fields.length) {
      const context = block(i + result.fields.length + 1, prContext);
      result.fields.splice(1, 0, ...context);
    }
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

  function relationState(node) {
    if (node.state === "open") return "未完了";
    if (node.state !== "closed" || !complete(sources.open)) return "未確認";
    return node.item.state_reason === "completed" ? "完了" : "終了（完了未確認）";
  }
  const hasOpenChild = (node, graph) => node.children.some(n => graph.get(n).state === "open");

  for (const action of ["expand", "collapse"]) {
    byId(action + "-goals").addEventListener("click", () => {
      for (const group of byId("purpose-tree").querySelectorAll("details")) group.open = action === "expand";
    });
  }

  // A task link can be shared. Resolve the path again after every refresh so
  // reparenting a task cannot leave the previous chain on screen.
  let traced = "";
  function tracePurpose() {
    const tree = byId("purpose-tree");
    const number = /^#purpose-([1-9]\d{0,14})$/.exec(location.hash)?.[1];
    const target = number ? byId("purpose-" + number) : null;
    const warning = byId("missing-purpose");
    warning.hidden = !number || !!target;
    if (!warning.hidden) {
      warning.replaceChildren(link("/issues/" + number, "#" + number), " の経路は表示範囲から確認できません。",
        includeClosed.checked ? "" : " 終了済みの場合は「終了した Issue を含める」を選んでください。");
    }
    const section = byId("purposes");
    const wasHidden = section.hidden;
    section.hidden = byId("purpose-jump").hidden = !tree.childElementCount &&
      !byId("unlinked-issues").childElementCount && !includeClosed.checked && !number;
    for (const row of tree.querySelectorAll("li")) {
      row.hidden = !!target && !row.contains(target);
    }
    tree.classList.toggle("tracing", !!target);
    byId("tree-actions").hidden = !!target || !tree.querySelector("details");
    byId("all-goals").hidden = !number;
    if (target) {
      for (const group of tree.querySelectorAll("details")) {
        if (group.contains(target)) group.open = true;
      }
      if (target.id !== traced) {
        target.focus({preventScroll: true});
        section.scrollIntoView();
      }
    } else if (wasHidden && !section.hidden && location.hash === "#purposes") {
      // The browser could not scroll to the hidden section on initial navigation.
      section.scrollIntoView();
    }
    traced = target?.id || "";
  }
  window.addEventListener("hashchange", tracePurpose);

  function showPurposes(issues, workGraph) {
    const tree = byId("purpose-tree");
    const visible = new Map(issues.map(item => [item.number, item]));
    const past = includeClosed.checked ? items(archive) : [];
    for (const item of past) {
      if (!item.pull_request && item.state === "closed" && !visible.has(item.number)) visible.set(item.number, item);
    }
    const graph = past.length ? issueGraph(issues, past) : workGraph;
    const seen = new Set();
    const live = item => graph.get(item.number).state === "open" && (label(item, "ready") || label(item, "in-progress"));
    function branch(item) {
      const id = item.number;
      const node = graph.get(id);
      seen.add(id);
      const row = el("li");
      row.dataset.purposeIssue = id;
      const header = el("div", null, "goal");
      const text = el("div");
      const outcome = el("p", node.purpose || "目的を確認してください");
      const title = link("/issues/" + id, "#" + id + " " + item.title);
      title.id = "purpose-" + id;
      text.append(outcome, title);
      header.append(text);
      const hold = workGraph.get(id)?.hold;
      if (hold || !node.purpose) text.append(note(hold || "目的が未記載です", true));
      if (node.state === "closed") {
        const status = item.state_reason === "completed" ? "完了" : item.state_reason === "not_planned" ? "見送り" : "終了";
        header.append(el("span", status, "tag dim"));
      } else if (id === purposeRoot) {
        header.append(el("span", "理念", "tag"));
      } else if (live(item)) {
        const active = label(item, "in-progress");
        const flagged = concerns(item, workGraph).length;
        const badge = flagged ? "要確認" : active ? "作業中" : complete(sources.open) ? "候補 " + level(item) : "候補未確認";
        header.append(el("span", badge, "tag " + (flagged ? "wait" : "good")));
      }
      row.append(header);
      let expanded = live(item);
      const children = el("ul");
      const branches = [];
      for (const n of node.children) {
        if (seen.has(n) || !visible.has(n)) continue;
        const child = branch(graph.get(n).item);
        branches.push(child);
        expanded ||= child.expanded;
      }
      for (const child of branches.sort((a, b) => Number(b.expanded) - Number(a.expanded))) children.append(child.row);
      if (children.childElementCount) {
        const group = el("details");
        group.id = "means-" + id;
        group.open = expanded || !node.parent;
        const summary = el("summary", "手段 " + children.childElementCount + " 件");
        summary.setAttribute("aria-label", "#" + id + " の" + summary.textContent);
        group.append(summary, children);
        row.append(group);
      }
      return {row, expanded};
    }
    const root = graph.get(purposeRoot);
    const rooted = root?.state === "open" && !root.invalid && !root.parent;
    tree.replaceChildren(...(rooted ? [branch(root.item).row] : []));
    const missing = [...visible.values()].filter(item => !seen.has(item.number));
    const unlinked = byId("unlinked-issues");
    unlinked.replaceChildren();
    if (missing.length) {
      unlinked.append(el("h3", "理念 #" + purposeRoot + " までの目的を要確認 · " + missing.length + " 件"));
      for (const item of missing) {
        const row = el("p");
        row.append(link("/issues/" + item.number, "#" + item.number + " " + item.title),
          "　" + (workGraph.get(item.number)?.hold || "親の経路を確認できません"));
        unlinked.append(row);
      }
    }
    const counts = [sources.open.value ? "未完了 " + issues.length + " 件" : "未完了分は未取得"];
    if (includeClosed.checked) counts.push(archive.value ? "終了 " + (visible.size - issues.length) + " 件" : "終了分は未取得");
    const partial = !complete(sources.open) || (includeClosed.checked && !complete(archive));
    byId("purpose-scope").textContent = counts.join(" · ") + "　" + (partial ?
      "取得できた範囲の記録です。最新の目的と手段は未確認です。" : "目的の下に、それを実現する手段が並びます。");
  }

  function relationLinks(node, graph) {
    if (!node) return;
    const box = el("div", null, "issue-relations");
    for (const [name, ids] of [["親", node.parent ? [node.parent] : []], ["子", node.children],
        ["先行", node.blockedBy], ["後続", node.blocks], ["関連", node.related]]) {
      if (!ids.length) continue;
      const row = el("div");
      row.dataset.kindRef = name;
      row.append(el("strong", name));
      for (const id of ids) {
        const other = graph.get(id);
        const a = link("/issues/" + id, "#" + id + " " + relationState(other));
        if (other.item) {
          a.title = other.item.title;
          a.setAttribute("aria-label", name + " " + a.textContent + " " + other.item.title);
        }
        row.append(a);
      }
      box.append(row);
    }
    if (box.childElementCount) return box;
  }

  function showRelations(issues, graph) {
    const list = [];
    let leaves = 0, reliable = complete(sources.open);
    for (const issue of issues) {
      const node = graph.get(issue.number);
      if (node.invalid || node.cycle) reliable = false;
      if (!hasOpenChild(node, graph)) leaves++;
      const links = relationLinks(node, graph);
      if (!links && !node.invalid && !node.cycle) continue;
      const row = el("article", null, "linked");
      row.dataset.issue = issue.number;
      row.append(link("/issues/" + issue.number, "#" + issue.number + " " + issue.title, "entry"));
      if (node.invalid || node.cycle) row.append(note(node.invalid ? "関係欄の書式を確認してください" : "関係が循環しています", true));
      if (links) row.append(links);
      list.push(row);
    }
    byId("relations").hidden = !list.length;
    byId("relations-summary").textContent = "Issue の関係 · " + (reliable ?
      "未完了の子を持たない Issue " + leaves + " 件（取得分）" : "集計保留");
    byId("relation-items").replaceChildren(...list);
  }

  function itemLink(item, badge, tone = "", preferred, {related, graph} = {}) {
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
    const relations = !pr && relationLinks(graph?.get(item.number), graph);
    const purpose = !pr && graph?.get(item.number)?.purpose;
    if (!refs.length && !showChecks && !relations && !purpose) return primary;
    const group = el("article", null, "linked");
    group.append(primary);
    if (purpose) {
      const trace = el("a", "目的をたどる", "trace");
      trace.href = "#purpose-" + item.number;
      trace.setAttribute("aria-label", "#" + item.number + " の目的をたどる");
      const why = el("div", purpose + " ", "why");
      if (byId("purpose-" + item.number)) why.append(trace);
      group.append(why);
    }
    if (refs.length) {
      const links = el("div", null, "crosslinks");
      links.append("関連", ...refs);
      group.append(links);
    }
    if (relations) group.append(relations);
    if (showChecks) group.append(prChecks(item));
    return group;
  }
  function metric(id, data, value, urgent = false) {
    const field = byId(id);
    field.textContent = !data.value || (limited(data) && value === 0) ? "—" :
      value + (limited(data) ? "+" : "") + (stale(data) ? "※" : "");
    field.classList.toggle("urgent", urgent && value > 0);
  }

  let zeroReady = false;
  function work() {
    const {open} = sources;
    const all = items(open);
    const issues = all.filter(i => !i.pull_request).sort(priorityOrder);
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
    const graph = issueGraph(all, stale(sources.history) ? [] : items(sources.history));
    const links = {related, graph};
    showPurposes(issues, graph);
    showRelations(issues, graph);
    const decisions = issues.filter(i => label(i, "decision"));
    const external = issues.filter(i => label(i, "blocked"));
    const other = issues.filter(i => !statusLabels(i).length);
    metric("open-issues", open, issues.length);
    metric("backlog-count", open, other.length);
    metric("decide", open, decisions.length, true);
    metric("blocked", open, external.length);
    metric("pulls", open, prs.length);
    const active = issues.filter(i => label(i, "in-progress"));
    metric("started", open, active.length);
    const alerts = [];
    for (const [name, text, tone, field] of [["incident","重大障害","bad","次の作業"],
                                            ["decision","判断待ち","wait","判断事項"],
                                            ["blocked","外部待ち","dim","再開条件"]]) {
      for (const item of issues.filter(i => label(i, name))) alerts.push(itemLink(item, text, tone, field, links));
    }
    if (open.failed) alerts.unshift(note("判断・待ち状況を取得できません。" +
      (open.at ? time(open.at) + " 時点の記録です。" : ""), true));
    rows("attention", alerts);
    const tasks = [];
    const ready = issues.filter(i => label(i, "ready") && !concerns(i, graph).length);
    // An unseen child can disqualify a parent. A partial candidate count is not a lower bound.
    if (limited(open)) byId("ready").textContent = "—";
    else metric("ready", open, ready.length);
    if (open.failed) tasks.push(note("作業一覧を取得できません。" + (open.at ? time(open.at) + " 時点" : ""), true));
    tasks.push(...prs.map(i => itemLink(i, i.draft ? "下書き" : "PR", "", null, links)),
      ...active.map(i => itemLink(i, "作業中", "", "次の作業", links)),
      ...ready.map(i => itemLink(i, (limited(open) ? "候補未確認 " : "候補 ") + level(i), "dim", "次の作業", links)));
    if (!tasks.length) tasks.push(note(!open.value ? "作業一覧は未取得です。0件とは判定していません。" :
      complete(open) ? "作業中の項目・着手候補はありません。" : "取得した記録に作業中の項目・着手候補はありません。全体は未確認です。"));
    rows("tasks", tasks);
    const flagged = issues.filter(i => concerns(i, graph).length);
    const warningRows = flagged.map(item => {
      const group = el("article");
      group.append(itemLink(item, "要確認" + (level(item) ? " " + level(item) : ""), "wait", "次の作業", links),
        note(concerns(item, graph).join("。"), true));
      return group;
    });
    if (flagged.length) warningRows.unshift(el("h3", "着手条件・状態の確認が必要 · " + flagged.length + " 件"));
    rows("work-warnings", warningRows, 1000);
    byId("backlog-summary").textContent = "Backlog · " + byId("backlog-count").textContent + (open.value ? " 件" : " 未取得");
    const backlogRows = other.map(i => itemLink(i, "Backlog" + (level(i) ? " " + level(i) : ""), "dim", "再開条件", links));
    if (!other.length) backlogRows.push(note(complete(open) ? "状態ラベルのない未完了 Issue はありません。" : "Backlog の全体は未確認です。"));
    rows("other-issues", backlogRows);
    const inventory = byId("inventory-note");
    inventory.textContent = !open.value ? (open.failed ? "一覧を取得できません。件数は未確認で、0件ではありません。" :
      "一覧は未取得です。表示の「—」は0件を意味しません。") :
      time(open.at) + " JST の取得結果。" + (stale(open) ? "※は前回の件数です。現在の状態は未確認です。" : "") +
      (limited(open) ? "全件を取得できていません。＋は取得分の下限、「—」は該当件数が不明です。" : "未完了 Issue 合計に PR は含みません。") +
      "各状態は重複する場合があるため足し合わせません。";
    inventory.classList.toggle("problem", !complete(open));
    const status = byId("work-status");
    status.textContent = !open.value ? "着手候補の有無は、一覧の取得後に確認できます。" : !complete(open) ?
      "着手候補の有無を全体では確認できません。取得済みの記録を表示しています。" :
      !issues.length ? "未完了 Issue は0件です。" + (prs.length ? "未統合 PR は " + prs.length + " 件あります。" : "未統合 PR もありません。") :
      !ready.length ? "着手候補は0件です。未完了 Issue は " + issues.length + " 件あります。待機理由・再開条件と Backlog を確認できます。" :
      "着手候補は " + ready.length + " 件です。優先度 S → A → B → C の順で表示します。";
    const waiting = byId("waiting");
    const held = issues.filter(i => !active.includes(i) && !ready.includes(i));
    waiting.hidden = !open.value || ready.length > 0 || !held.length;
    byId("waiting-summary").textContent = "待機理由・再開条件と Backlog · " + held.length + " 件" + (complete(open) ? "" : "（取得済み記録）");
    rows("waiting-items", held.map(item => {
      const tag = label(item, "decision") ? "判断待ち" : label(item, "blocked") ? "外部待ち" :
        concerns(item, graph).length ? "要確認" : label(item, "incident") ? "重大障害" : "Backlog";
      const group = el("article");
      group.append(itemLink(item, tag + (level(item) ? " " + level(item) : ""), "dim",
        label(item, "decision") ? "判断事項" : "再開条件", links));
      if (!workFields(item.body, label(item, "decision") ? "判断事項" : "再開条件")
          .some(([name]) => ["再開条件", "判断事項"].includes(name)))
        group.append(note(label(item, "decision") ? "判断事項は Issue 本文で確認してください。" : "再開条件は定型欄に未記載です。Issue 本文で確認してください。"));
      if (concerns(item, graph).length) group.append(note(concerns(item, graph).join("。"), true));
      return group;
    }), 1000);
    if (complete(open)) {
      if (!ready.length && !zeroReady) waiting.open = true;
      zeroReady = !ready.length;
    }
    const versions = byId("versions");
    versions.replaceChildren();
    for (const name of [...products, ...Object.keys(development)]) {
      const product = sources[name] ?? {value: development[name], failed: false};
      const area = "area-" + name;
      const count = issues.filter(i => label(i, area)).length;
      const row = el("div", null, "line");
      row.append(link("/issues?q=is%3Aopen+is%3Aissue+label%3A" + area, name),
        el("span", product.value ?? "未確認"),
        note((!complete(open) ? "件数未確認" : "未完了 " + count + "件") +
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
    if (history.value && !incomplete) remember();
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
      detail.id = "ci-failures";
      detail.append(el("summary", "PR の失敗履歴（解消済みを含む）"), ...failures.slice(0, 5).map(runRow));
      result.push(detail);
    }
    byId("runs").replaceChildren(...result);
  }
  function draw() {
    const focus = document.activeElement;
    const relationRow = focus?.closest("[data-issue]")?.dataset.issue;
    const relationKind = focus?.closest("[data-kind-ref]")?.dataset.kindRef;
    const scope = focus?.closest("section")?.id;
    const focusId = focus?.id || (focus?.matches("summary") && focus.parentElement.id);
    const scroll = [window.scrollX, window.scrollY];
    const details = [...document.querySelectorAll("main details[id]")].map(node => [node, node.open]);
    work();
    timeline();
    ci();
    for (const [node, open] of details) {
      if (!node.isConnected && byId(node.id)) byId(node.id).open = open;
    }
    tracePurpose();
    if (focus && (!focus.isConnected || focus.closest("[hidden]")) && scope) {
      let replacement = focusId ? byId(focusId) : null;
      if (replacement?.matches("details")) replacement = replacement.querySelector("summary");
      if (!replacement && focus.matches("a")) {
        replacement = [...byId(scope).querySelectorAll("a")].find(a => a.href === focus.href &&
          a.closest("[data-issue]")?.dataset.issue === relationRow &&
          a.closest("[data-kind-ref]")?.dataset.kindRef === relationKind && a.getClientRects().length);
      }
      if (replacement?.closest("[hidden]")) replacement = null;
      if (replacement) {
        replacement.focus({preventScroll: true});
        window.scrollTo(...scroll);
      } else {
        // The old control is gone or hidden. Show the containing section as a
        // keyboard exit; retaining the old scroll position could hide it too.
        replacement = byId(scope);
        replacement.tabIndex = -1;
        replacement.focus();
      }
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
    const fresh = byId("fresh");
    fresh.textContent = !open.at ? "作業一覧は未取得" :
      (!complete(open) ? "一部未確認 · 前回取得" : "作業一覧の取得") + "　" + time(open.at) + " JST";
    fresh.style.color = !complete(open) ? "var(--warning)" : "var(--success)";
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
    if (includeClosed.checked && (force || Date.now() >= archive.next)) queue.push(archive);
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
  includeClosed.addEventListener("change", async () => {
    if (includeClosed.checked) {
      includeClosed.disabled = true;
      byId("purpose-scope").textContent = "終了した Issue を確認中";
      await load(archive);
      archive.next = Date.now() + archive.interval * minute;
      includeClosed.disabled = false;
    }
    draw();
  });
  document.addEventListener("visibilitychange", () => {
    if (document.hidden) clearTimeout(timer);
    else update();
  });
  draw();
  update();
})();
