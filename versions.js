// Each saved page knows only its own version. Load the public list on the product root.
(async () => {
  const select = document.getElementById("version");
  const note = document.getElementById("version-note");
  const {root, route} = select.dataset;
  const current = select.value;
  const ja = document.documentElement.lang === "ja";
  const release = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-(alpha|beta|rc|preview)\.[1-9]\d*)?$/;
  const target = version => {
    const path = version === "next" ? "next/" : "v/" + version + "/";
    const url = new URL(root + path + route, location.href);
    url.search = location.search;
    url.hash = location.hash;
    return url;
  };
  try {
    const response = await fetch(root + "versions.json", {cache: "no-store"});
    if (!response.ok) throw Error();
    const {latest, versions} = await response.json();
    if (!Array.isArray(versions) || !versions.includes(current) ||
        versions.some(v => typeof v !== "string" || (v !== "next" && !release.test(v))) ||
        (latest !== null && (!versions.includes(latest) || latest === "next" || latest.includes("-")))) {
      throw Error();
    }
    select.replaceChildren(...versions.map(v => new Option(v, v, v === current, v === current)));
    select.disabled = versions.length === 1;
    select.addEventListener("change", () => {
      const next = select.value;
      select.value = current;
      if (versions.includes(next)) location.assign(target(next));
    });
    if (latest && latest !== current) {
      const link = document.createElement("a");
      link.href = target(latest);
      link.textContent = (ja ? "最新の安定版 " : "Latest stable ") + latest;
      note.append(" ", link);
      note.hidden = false;
    }
  } catch {
    const link = document.createElement("a");
    link.href = document.getElementById("lookup").dataset.root + (ja ? "ja/" : "") + "#versions";
    link.textContent = ja ? "トップで版を選ぶ" : "Choose a version on the home page";
    note.append(ja ? " 版一覧を読み込めません。 " : " Version list unavailable. ", link);
    note.hidden = false;
  }
})();
