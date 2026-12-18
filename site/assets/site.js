"use strict";
const one = (selector, root = document) => root.querySelector(selector);
const all = (selector, root = document) => [...root.querySelectorAll(selector)];
const t = (english, japanese) => document.documentElement.lang === "ja" ? japanese : english;

const learn = one(".learn");
document.addEventListener("keydown", event => {
    if (event.key === "Escape" && learn?.open) {
        learn.open = false;
        one("summary", learn).focus();
        event.stopImmediatePropagation();
    }
});
for (const name of ["click", "focusin"]) {
    document.addEventListener(name, event => {
        if (learn?.open && !learn.contains(event.target)) learn.open = false;
    });
}

for (const trigger of all(".menu,.guide-toggle")) {
    const panel = document.getElementById(trigger.getAttribute("aria-controls"));
    const expand = open => {
        panel.classList.toggle("open", open);
        trigger.setAttribute("aria-expanded", String(open));
    };
    trigger.addEventListener("click", () => {
        const opening = !panel.classList.contains("open");
        expand(opening);
        if (opening) (one("[aria-current]", panel) ?? one("a", panel)).focus();
    });
    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && panel.classList.contains("open")) {
            expand(false);
            trigger.focus();
        }
    });
    document.addEventListener("click", event => {
        if (!trigger.contains(event.target) && (!panel.contains(event.target) || event.target.closest("a"))) {
            expand(false);
        }
    });
}
learn?.addEventListener("click", event => {
    if (event.target.closest("a")) learn.open = false;
});

for (const bar of all("[data-tabs]")) {
    const buttons = all("button", bar);
    for (const button of buttons) {
        button.addEventListener("click", () => {
            for (const item of buttons) {
                item.setAttribute("aria-pressed", String(item === button));
                document.getElementById(item.getAttribute("aria-controls")).hidden = item !== button;
            }
        });
    }
}

function addCopyButton(block) {
    if (!one("code", block)) return;
    const button = document.createElement("button");
    button.className = "copy";
    button.title = t("Copy code", "コードをコピー");
    button.setAttribute("aria-label", button.title);
    button.innerHTML = '<svg class="icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" aria-hidden="true"><rect x="8" y="8" width="13" height="13" rx="2"/><path d="M15 5V3H3v12h2"/></svg>';
    block.append(button);
}
for (const block of all("article pre,.editor,.preview")) addCopyButton(block);

for (const button of all(".copy-program")) {
    button.hidden = false;
    const label = one("span", button);
    const original = label.textContent;
    let timer;
    button.addEventListener("click", async () => {
        clearTimeout(timer);
        const panel = button.closest("[data-program]");
        try {
            await navigator.clipboard.writeText(panel.dataset.program);
            label.textContent = t("Copied", "コピーしました");
        } catch {
            // The guide shows the complete file in source order, ready to select manually.
            label.textContent = panel.matches(".schema-flow") ? t("Download ZIP", "ZIP を取得") : t("Copy in guide", "全文からコピー");
            one(".full-code", panel).focus();
        }
        timer = setTimeout(() => { label.textContent = original; }, 2000);
    });
}

document.addEventListener("click", async event => {
    const button = event.target.closest(".copy");
    if (!button) return;
    const code = one("pre:not([hidden]) code", button.parentNode);
    if (!code) return;
    try {
        await navigator.clipboard.writeText(code.textContent);
        button.setAttribute("data-state", t("Copied", "コピー済み"));
    } catch {
        const range = document.createRange();
        range.selectNodeContents(code);
        const selection = window.getSelection();
        selection.removeAllRanges();
        selection.addRange(range);
        button.setAttribute("data-state", t("Press Ctrl/Cmd+C", "Ctrl/Cmd+C でコピー"));
    }
    setTimeout(() => button.removeAttribute("data-state"), 1800);
});

// Follow a deep link across languages, including old anchors before a renamed heading.
// 検索や目次から開いた節を保つ。見出しの直前に残した旧 ID からも移動できる。
const language = one(".lang");
if (language && one("article [data-alternate]")) {
    const translateSection = () => {
        let id;
        try { id = decodeURIComponent(location.hash.slice(1)); }
        catch { id = ""; }
        let section = document.getElementById(id);
        if (section?.matches("article a[id]:not([href])")) section = section.nextElementSibling;
        language.hash = section?.dataset.alternate ?? "";
    };
    window.addEventListener("hashchange", translateSection);
    translateSection();
}

const toc = all(".toc a");
if (toc.length) {
    const targets = toc.map(a => document.getElementById(decodeURIComponent(a.hash.slice(1))));
    let current;
    const track = () => {
        const index = targets.findLastIndex(target => target.getBoundingClientRect().top < 130);
        if (index === current) return;
        toc[current]?.removeAttribute("aria-current");
        current = index;
        toc[current]?.setAttribute("aria-current", "location");
    };
    window.addEventListener("scroll", track, { passive: true });
    track();
}
const active = one(".side [aria-current]");
if (active) {
    const side = active.closest(".side");
    if (active.offsetTop + active.offsetHeight > side.clientHeight)
        side.scrollTop = Math.max(0, active.offsetTop - side.clientHeight / 2);
}
for (const link of all(".local-toc a")) {
    link.addEventListener("click", () => { link.closest("details").open = false; });
}

const dialog = one("#search");
const input = one("input", dialog);
const results = one(".matches", dialog);
const base = dialog.dataset.base;
const normalize = value => value.normalize("NFKC").toLowerCase();
const shortcuts = ["docs/", "docs/quick-start/", "docs/public-types/", "docs/use-cases/"];
let index;

function prepareSearch({guides, examples, api}) {
    const rows = [];
    function add(route, group, heading, text, aliases = [], member = "") {
        rows.push({route, group, heading, text, member,
            names: [heading, ...aliases].map(normalize), content: normalize(text)});
    }
    for (const [route, label, category, title, sections] of guides) {
        for (const [slug, heading, text] of sections) {
            if (slug) add(route + "#" + slug, label, heading, text);
            else add(route, category, label, text, [title]);
        }
    }
    function example(key) {
        const numbered = /^\d+$/.test(key);
        const group = numbered ? t("Example", "利用例") : t("Workflow", "実務例");
        return {route: "playground/?" + (numbered ? "case=" : "workflow=") + key, label: group + " " + key};
    }
    for (const [key, [title, description]] of Object.entries(examples)) {
        const {route, label} = example(key);
        const aliases = [key, label];
        if (/^\d+$/.test(key)) {
            for (const n of new Set([key, String(Number(key))])) {
                for (const prefix of ["", "#", "case ", "example ", "例", "例 ", "利用例", "利用例 "])
                    aliases.push(prefix + n);
            }
        }
        add(route, "Playground · " + label, title, description, aliases);
    }
    for (const [signature, key] of api) {
        const {route, label} = example(key);
        const name = signature.split("(")[0].split(" {")[0].replace(/<[^>]*>/g, "");
        const member = normalize(name.split(".").pop());
        add(route, "API → Playground", signature, label + " · " + examples[key][0], [name], member);
    }
    return rows;
}

function search() {
    if (!index) return;
    const query = normalize(input.value).replaceAll("immutive.structuralview.", "").trim();
    const words = query.split(/\s+/).filter(Boolean);
    const matches = [];
    for (const row of index) {
        const {names, member, content} = row;
        let score;
        if (!query) {
            if (!shortcuts.includes(row.route)) continue;
            score = -shortcuts.indexOf(row.route);
        } else if (names[0] === query) score = 110;
        else if (names.includes(query)) score = 100;
        else if (member === query) score = row.route.includes("?case=") ? 91 : 90;
        else if (names.some(name => name.startsWith(query))) score = 80;
        else if (words.every(word => names.some(name => name.includes(word)))) score = member ? 50 : 70;
        else if (!member && words.every(word => content.includes(word) || names.some(name => name.includes(word)))) {
            score = words.some(word => names[0].includes(word)) ? 20 : 10;
        } else continue;
        if (query && row.route.startsWith("docs/") && !row.route.includes("#")) score++;
        matches.push({row, score});
    }
    matches.sort((a, b) => b.score - a.score);
    results.replaceChildren();
    const status = one("[role=status]", dialog);
    status.textContent = query ? matches.length + t(" results", " 件") : t("Quick links", "よく使うガイド");
    if (!matches.length) results.textContent = t("No matches. Try a shorter term.", "一致する項目がありません。短い語で試してください。");
    function show(start) {
        const end = Math.min(start + 12, matches.length);
        for (const {row, score} of matches.slice(start, end)) {
            const link = document.createElement("a");
            link.href = base + row.route;
            const group = document.createElement("small");
            group.textContent = row.group;
            const label = document.createElement("strong");
            label.textContent = row.heading;
            link.append(group, label);
            if (row.member) link.className = "api-hit";
            if (row.text && query) {
                const excerpt = document.createElement("span");
                const position = score < 50 ? Math.max(...words.map(word => row.content.indexOf(word))) : 0;
                const offset = Math.max(0, position - 28);
                excerpt.textContent = (offset ? "…" : "") + row.text.slice(offset, offset + 128);
                link.append(excerpt);
            }
            results.append(link);
        }
        if (start) results.children[start].focus();
        if (end === matches.length) return;
        const more = document.createElement("button");
        more.textContent = t("Show more", "続きを表示") + " · " + end + " / " + matches.length;
        more.onclick = () => { more.remove(); show(end); };
        results.append(more);
    }
    show(0);
    results.scrollTop = 0;
}

async function openSearch() {
    if (dialog.open) return;
    dialog.showModal();
    input.select();
    if (!index) {
        results.textContent = t("Loading guides…", "ガイドを読み込んでいます…");
        try {
            const response = await fetch(base + "search.json?v=" + dialog.dataset.revision);
            if (!response.ok) throw new Error(response.status);
            index = prepareSearch(await response.json());
        } catch {
            results.textContent = t("Could not load the search index. Close and retry.", "検索データを読み込めません。閉じてもう一度お試しください。");
            return;
        }
    }
    search();
}
for (const trigger of all(".search,[data-open-search]")) trigger.addEventListener("click", openSearch);
input.addEventListener("input", search);
dialog.addEventListener("click", event => {
    if (event.target === dialog || event.target.closest("a")) dialog.close();
});
document.addEventListener("keydown", event => {
    if (event.isComposing) return;
    if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "k") {
        event.preventDefault();
        openSearch();
    }
    if (!dialog.open) return;
    if (event.key === "Escape") {
        event.preventDefault();
        dialog.close();
        return;
    }
    if (event.key === "Enter" && event.target === input) {
        event.preventDefault();
        one("a", results)?.click();
    }
    if (["ArrowDown", "ArrowUp"].includes(event.key)) {
        event.preventDefault();
        const list = [input, ...all("a,button", results)];
        const step = event.key === "ArrowDown" ? 1 : -1;
        list[(list.indexOf(event.target) + step + list.length) % list.length].focus();
    }
});

for (const members of all(".member-index")) {
    const query = one("input", members), scope = one("select", members);
    const entries = all("li", members).map(item => [item, item.firstChild.textContent.toLowerCase()]);
    function updateMembers() {
        const words = query.value.trim().toLowerCase().split(/\s+/);
        let count = 0;
        for (const [row, name] of entries) {
            row.hidden = (scope?.value && row.dataset.use !== scope.value) || !words.every(word => name.includes(word));
            if (!row.hidden) count++;
        }
        one("output", members).textContent = count + " / " + entries.length;
        one("ul", members).scrollTop = 0;
    }
    query.addEventListener("input", updateMembers);
    scope?.addEventListener("change", updateMembers);
    updateMembers();
}
