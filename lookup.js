(() => {
  const nav = document.querySelector('#primary');
  const menu = document.querySelector('#menu');
  const switcher = document.querySelector('.switcher');
  if (menu && nav) {
    const toggle = open => {
      menu.setAttribute('aria-expanded', String(open));
      nav.classList.toggle('open', open);
      if (open) nav.querySelector('a:not(.switcher a), summary')?.focus();
      else if (switcher) switcher.open = false;
    };
    menu.onclick = () => toggle(!nav.classList.contains('open'));
    matchMedia('(max-width:920px)').addEventListener('change', () => toggle(false));
    for (const event of ['focusin', 'click']) {
      document.addEventListener(event, ({target}) => {
        if (switcher && !switcher.contains(target)) switcher.open = false;
        if (!target.closest('#primary, #menu') || (event === 'click' && target.closest('#primary a'))) toggle(false);
      });
    }
    document.addEventListener('keydown', e => {
      if (e.key !== 'Escape') return;
      if (switcher?.open) {
        switcher.open = false;
        switcher.querySelector('summary').focus();
      } else if (nav.classList.contains('open')) {
        toggle(false);
        menu.focus();
      }
    });
  }
  const sidebar = document.querySelector('.sidebar details');
  if (sidebar) {
    const small = matchMedia('(max-width:820px)');
    const fit = () => { sidebar.open = !small.matches; };
    fit();
    small.addEventListener('change', fit);
  }
})();
(() => {
  const el = id => document.getElementById(id);
  const form = el("lookup");
  const dialog = el("search");
  const query = el("query");
  const stage = el("stage");
  const hits = el("hits");
  const more = el("more");
  const lang = document.documentElement.lang;
  const ja = lang === "ja";
  const labels = Object.fromEntries(Array.from(stage.options, o => [o.value, o.text]));
  const root = new URL(form.dataset.root, location.href);
  const normalize = text => text.normalize("NFKC").toLowerCase();
  let entries;
  let rows = [];
  let offset = 0;
  function refresh() {
    const tokens = normalize(query.value.trim()).split(/\s+/).filter(Boolean);
    const active = tokens.length || stage.value !== "all";
    rows = active ? entries.filter(entry =>
      (stage.value === "all" || entry.row[2] === stage.value) &&
      tokens.every(word => entry.body.includes(word))) : [];
    rows.sort((a,b) => tokens.filter(word => b.heading.includes(word)).length -
                       tokens.filter(word => a.heading.includes(word)).length);
    let message = ja ? rows.length + " 件" : rows.length + " results";
    if (!rows.length) {
      message = stage.value === "all"
        ? (ja ? "0 件。別の検索語を試してください。" : "0 results. Try another search term.")
        : (ja ? "0 件。絞り込みを「すべての版」に変更してみてください。" : "0 results. Change the filter to All versions.");
    }
    el("found").textContent = active ? message : "";
    hits.replaceChildren();
    offset = 0;
    appendResults();
    hits.scrollTop = 0;
  }
  function appendResults() {
    const batch = rows.slice(offset, offset + 8);
    let first;
    for (const {row:[title, group, kind, path]} of batch) {
      const href = new URL(path, root);
      if (href.origin !== root.origin && !["https://github.com","https://immutive.github.io"].includes(href.origin)) continue;
      const item = document.createElement("li");
      const anchor = document.createElement("a");
      anchor.textContent = title;
      anchor.href = href;
      const meta = document.createElement("small");
      meta.textContent = labels[kind] + " · " + group;
      anchor.setAttribute("aria-label", title + " · " + meta.textContent);
      item.append(anchor, meta);
      hits.append(item);
      first ??= anchor;
    }
    offset += batch.length;
    more.hidden = offset >= rows.length;
    return first;
  }
  form.hidden = false;
  const open = () => {
    dialog.showModal();
    (query.disabled ? el("close-search") : query).focus();
  };
  el("search-open").addEventListener("click", open);
  el("close-search").addEventListener("click", () => dialog.close());
  document.addEventListener("keydown", e => {
    if (e.key === "/" && !dialog.open && !e.altKey && !e.ctrlKey && !e.metaKey &&
        !e.target.closest("input, textarea, select, [contenteditable]")) {
      e.preventDefault();
      open();
    }
  });
  dialog.addEventListener("keydown", e => {
    // On search inputs Chromium otherwise consumes the first Escape to clear the text.
    if (e.key === "Escape" && !e.isComposing) {
      e.preventDefault();
      dialog.close();
    }
  });
  dialog.addEventListener("click", e => {
    if (e.target === dialog || e.target.closest("#hits a")) dialog.close();
  });
  form.addEventListener("submit", e => e.preventDefault());
  fetch(new URL("catalog." + lang + ".json", root)).then(r => {
    if (!r.ok) throw Error("Unavailable");
    return r.json();
  }).then(data => {
    if (data.some(row => row[2] === "candidate")) {
      labels.candidate = ja ? "品質評価の候補" : "Quality candidates";
      stage.add(new Option(labels.candidate, "candidate"));
    }
    entries = data.map(row => {
      const aliases = row[3].endsWith("/docs/quality.md") ? " quality policy 品質保証方針" :
        row[3].endsWith("#quality") ? " quality 品質" :
        row[3].startsWith("examples/") ? " アプリ app" : "";
      return {row, heading:normalize(row[0] + aliases), body:normalize([row[0],row[1],row[4],aliases].join(" "))};
    });
    query.oninput = stage.onchange = refresh;
    more.onclick = () => appendResults()?.focus();
    refresh();
  }).catch(() => {
    query.disabled = stage.disabled = true;
    el("found").textContent = ja ? "検索を読み込めません。製品一覧から開いてください。" :
                                   "Search unavailable. Browse the product links.";
  });
})();
