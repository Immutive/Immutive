"use strict";
const one = (selector, root = document) => root.querySelector(selector);
const all = (selector, root = document) => [...root.querySelectorAll(selector)];
const t = (english, japanese) => document.documentElement.lang === "ja" ? japanese : english;

for (const trigger of all(".menu,.guide-toggle")) {
    const panel = document.getElementById(trigger.getAttribute("aria-controls"));
    const expand = open => {
        panel.classList.toggle("open", open);
        trigger.setAttribute("aria-expanded", String(open));
    };
    trigger.addEventListener("click", () => {
        const opening = !panel.classList.contains("open");
        expand(opening);
        if (opening) one("[aria-current],a", panel).focus();
    });
    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && panel.classList.contains("open")) {
            expand(false);
            trigger.focus();
        }
    });
    document.addEventListener("click", event => {
        if (!trigger.contains(event.target) && !panel.contains(event.target)) expand(false);
    });
}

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

for (const block of all("article pre,.editor,.preview")) {
    if (!one("code", block)) continue;
    const button = document.createElement("button");
    button.className = "copy";
    button.title = t("Copy code", "コードをコピー");
    button.setAttribute("aria-label", button.title);
    button.innerHTML = '<svg class="icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" aria-hidden="true"><rect x="8" y="8" width="13" height="13" rx="2"/><path d="M15 5V3H3v12h2"/></svg>';
    block.append(button);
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
if (active) active.parentNode.scrollTop = Math.max(0, active.offsetTop - 170);

const dialog = one("#search");
const input = one("input", dialog);
const results = one(".matches", dialog);
const base = dialog.dataset.base;
const normalize = value => value.normalize("NFKC").toLowerCase();
let index;
function search() {
    if (!index) return;
    const words = normalize(input.value).split(/\s+/).filter(Boolean);
    const matches = [];
    for (const [route, label, category, title, text] of index) {
        const heading = normalize(label + " " + title);
        const content = normalize(text);
        if (!words.every(word => heading.includes(word) || content.includes(word))) continue;
        const score = words.filter(word => heading.includes(word)).length * 4
            + Number(words.some(word => normalize(label).startsWith(word)));
        const start = Math.max(0, content.indexOf(words[0]) - 36);
        const snippet = words.length && score === 0 ? text.slice(start, start + 120) : title;
        matches.push({score, route, label, category, snippet});
    }
    results.replaceChildren();
    for (const match of matches.sort((a, b) => b.score - a.score)) {
        const link = document.createElement("a");
        link.href = base + match.route;
        const label = document.createElement("strong");
        label.textContent = match.category + " / " + match.label;
        const excerpt = document.createElement("span");
        excerpt.textContent = match.snippet;
        link.append(label, excerpt);
        results.append(link);
    }
    one("[role=status]", dialog).textContent = matches.length + t(" results", " 件");
    if (!matches.length) results.textContent = t("No guides found.", "一致するガイドがありません。");
    results.scrollTop = 0;
}

async function openSearch() {
    if (dialog.open) return;
    dialog.showModal();
    input.select();
    if (!index) {
        results.textContent = t("Loading guides…", "ガイドを読み込んでいます…");
        try {
            const response = await fetch(base + "search.json");
            if (!response.ok) throw new Error(response.status);
            index = await response.json();
        } catch {
            results.textContent = t("Could not load the search index. Close and retry.", "検索データを読み込めません。閉じてもう一度お試しください。");
            return;
        }
    }
    search();
}
one(".search").addEventListener("click", openSearch);
input.addEventListener("input", search);
dialog.addEventListener("click", event => {
    if (event.target === dialog || event.target.closest("a")) dialog.close();
});
document.addEventListener("keydown", event => {
    if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "k") {
        event.preventDefault();
        openSearch();
    }
    if (!dialog.open) return;
    if (event.key === "Escape" && !event.isComposing) {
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
        const list = [input, ...all("a", results)];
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
