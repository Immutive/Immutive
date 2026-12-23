// The archive and the selector both use directory URLs. Keep the repository
// prefix and language even when the site is hosted below a custom base path.
(() => {
  const html = document.documentElement;
  const select = document.querySelector('#version');
  const note = document.querySelector('#version-note');
  const {version, base} = html.dataset;
  const local = new URL(base, location.href);
  const ja = html.lang === 'ja';
  const t = (en, jp) => ja ? jp : en;
  const prefix = id => id === 'next' ? 'next/' : 'v/' + id + '/';
  const standalone = !local.pathname.endsWith('/' + prefix(version));
  const root = new URL(version === 'next' ? '../' : '../../', local);
  const current = location.pathname.slice(local.pathname.length).replace(/index\.html$/, '');
  const query = new URLSearchParams(location.search);
  const messages = note.hidden ? [] : [note.textContent];
  const preview = id => id.includes('-preview.');

  function show(message) {
    messages.push(message);
    note.replaceChildren(...messages.flatMap(n => [n, ' ']));
    note.hidden = false;
  }

  function describe(channel) {
    if (preview(channel)) return t('Public preview. Features may change.', '公開プレビュー版です。機能は変更される場合があります。');
    return channel === 'next'
      ? t('Development build (main). Features may change.', '開発版（main）です。機能は変更される場合があります。')
      : t('You are viewing an older release.', '過去のリリースを表示しています。');
  }

  async function get(url) {
    const result = await fetch(url, {cache: 'no-store'});
    if (!result.ok) throw new Error(String(result.status));
    return result.json();
  }

  async function equivalent(target) {
    const dir = new URL(prefix(target), root);
    const paths = await get(new URL('route-map.json', dir));
    const exists = paths.includes(current);
    const url = new URL(exists ? current : (ja ? 'ja/' : ''), dir);
    if (exists) {
      url.search = location.search;
      url.searchParams.delete('sv-missing');
      url.hash = location.hash;
    } else {
      url.searchParams.set('sv-missing', '1');
    }
    return url;
  }

  if (query.has('case') || query.has('workflow')) {
    const link = document.createElement('a');
    link.href = 'https://github.com/Immutive/Immutive/blob/main/docs/retirement.md';
    link.textContent = t('View the v0 archive record', 'v0 の保管記録を見る');
    show(t('This v0 example has been retired. The Playground now opens a configuration review.',
           'この v0 の例は終了しました。新しい Playground では設定レビューを表示します。'));
    show(link);
  }
  if (query.has('sv-missing')) {
    show(t('That page is unavailable in this version. Showing its home page.',
           'この版には該当ページがありません。この版のトップを表示しています。'));
  }
  // A route may still exist after an overload or a Playground feature was removed.
  function unavailableOption(key, attribute) {
    const options = [...document.querySelectorAll('[' + attribute + ']')];
    return query.has(key) && options.length && !options.some(el => el.getAttribute(attribute) === query.get(key));
  }
  if ((location.hash && !document.getElementById(location.hash.slice(1))) ||
      unavailableOption('tab', 'data-view') || unavailableOption('file', 'data-file')) {
    show(t('The requested section or option is unavailable in this version.',
           '指定された節または操作は、この版にはありません。'));
  }
  if (!messages.length && (version === 'next' || preview(version))) show(describe(version));
  if (standalone || location.protocol === 'file:') return;

  const unavailable = () =>
    show(t('Could not load the version list. Reload the page to retry.',
           '版の情報を取得できません。ページを再読み込みしてください。'));

  async function load() {
    const {latest, versions} = await get(new URL('versions.json', root));
    if (!versions.includes(version)) throw new Error('stale index');
    select.replaceChildren();
    let group;
    for (const id of versions) {
      const option = new Option(id, id, false, id === version);
      if (id === latest) option.setAttribute('aria-label', id + t(' (latest stable)', '（最新安定版）'));
      if (id === 'next' || versions.length <= 6) {
        select.add(option);
      } else {
        const minor = preview(id) ? t('Public previews', '公開プレビュー') : 'v' + id.replace(/\.\d+$/, '.x');
        if (group?.label !== minor) {
          group = document.createElement('optgroup');
          group.label = minor;
          select.append(group);
        }
        group.append(option);
      }
    }
    select.disabled = versions.length < 2;
    select.addEventListener('change', async () => {
      const target = select.value;
      select.value = version;
      try {
        location.assign(await equivalent(target));
      } catch {
        unavailable();
      }
    });
    const preferred = versions[0];
    if (preferred !== version) {
      if (version !== 'next' && !preview(version)) show(describe(version));
      const link = document.createElement('a');
      link.textContent = (latest ? t('Latest stable', '最新安定版') : t('Latest preview', '最新プレビュー版')) + ' v' + preferred;
      link.href = await equivalent(preferred);
      show(link);
    }
  }
  load().catch(unavailable);
})();
