// Localize the loading screen, then switch in place without losing the draft or reopening SQLite.
const appTitle = {en: document.title.split(" · ")[0], ja: document.currentScript.dataset.ja};
function setAppLanguage(ja, updateUrl = true) {
    const lang = ja ? "ja" : "en";
    document.documentElement.lang = lang;
    document.title = appTitle[lang] + " · Immutive";
    document.getElementById("editor")?.setAttribute("aria-label", appTitle[lang]);
    if (updateUrl) {
        const url = new URL(location.href);
        url.searchParams.set("lang", lang);
        history.replaceState(history.state, "", url);
    } else if (ja) {
        const loading = document.getElementById("loading");
        if (loading) loading.textContent = appTitle.ja + "を読み込んでいます…";
    }
}
setAppLanguage(new URL(location.href).searchParams.get("lang") === "ja", false);

// Focusing alone can leave the first inputs below the fold on a phone.
function focusSection(heading) {
    heading.focus({preventScroll: true});
    heading.scrollIntoView({block: "start"});
}
