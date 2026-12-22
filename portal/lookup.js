(() => {
  const el = id => document.getElementById(id);
  const form = el("lookup");
  const query = el("query");
  const stage = el("stage");
  const lang = document.documentElement.lang;
  const ja = lang === "ja";
  const labels = ja ? {stable:"公開版", dev:"開発版", candidate:"品質候補"} :
                      {stable:"Released", dev:"Development", candidate:"Quality candidate"};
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
  form.addEventListener("submit", e => e.preventDefault());
  fetch(new URL("catalog." + lang + ".json", root)).then(r => {
    if (!r.ok) throw Error("Unavailable");
    return r.json();
  }).then(data => {
    entries = data.map(row => ({row, heading:normalize(row[0]), body:normalize([row[0],row[1],row[4]].join(" "))}));
    const refresh = () => {limit = 8; show();};
    query.oninput = stage.onchange = refresh;
    el("more").onclick = () => {limit += 8; show();};
    refresh();
  }).catch(() => {
    query.disabled = stage.disabled = true;
    el("found").textContent = ja ? "検索を読み込めません。下の製品一覧から開いてください。" :
                                   "Search unavailable. Browse the product links below.";
  });
})();
