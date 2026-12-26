(() => {
  const el = id => document.getElementById(id);
  const form = el("lookup");
  const dialog = el("search");
  const query = el("query");
  const stage = el("stage");
  const lang = document.documentElement.lang;
  const ja = lang === "ja";
  const labels = Object.fromEntries(Array.from(stage.options, o => [o.value, o.text]));
  const root = new URL(form.dataset.root, location.href);
  const normalize = text => text.normalize("NFKC").toLowerCase();
  let entries;
  let limit = 8;
  function show() {
    const tokens = normalize(query.value.trim()).split(/\s+/).filter(Boolean);
    const active = tokens.length || stage.value !== "all";
    const rows = active ? entries.filter(entry =>
      (stage.value === "all" || entry.row[2] === stage.value) &&
      tokens.every(word => entry.body.includes(word))) : [];
    rows.sort((a,b) => tokens.filter(word => b.heading.includes(word)).length -
                       tokens.filter(word => a.heading.includes(word)).length);
    el("found").textContent = !active ? "" : ja ? rows.length + " 件" : rows.length + " results";
    el("hits").replaceChildren();
    for (const {row:[title, group, kind, path]} of rows.slice(0,limit)) {
      const href = new URL(path, root);
      if (href.origin !== root.origin && !["https://github.com","https://immutive.github.io"].includes(href.origin)) continue;
      const item = document.createElement("li");
      const anchor = document.createElement("a");
      anchor.textContent = title;
      anchor.href = href;
      const meta = document.createElement("small");
      meta.textContent = labels[kind] + " · " + group;
      item.append(anchor, meta);
      el("hits").append(item);
    }
    el("more").hidden = rows.length <= limit;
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
    const refresh = () => {limit = 8; show();};
    query.oninput = stage.onchange = refresh;
    el("more").onclick = () => {limit += 8; show();};
    refresh();
  }).catch(() => {
    query.disabled = stage.disabled = true;
    el("found").textContent = ja ? "検索を読み込めません。製品一覧から開いてください。" :
                                   "Search unavailable. Browse the product links.";
  });
})();
