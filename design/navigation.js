(() => {
  const locale = document.querySelector('#locale-switch');
  if (locale) {
    const syncSection = () => { locale.hash = location.hash; };
    syncSection();
    window.addEventListener('hashchange', syncSection);
  }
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
    matchMedia('(--at-menu)').addEventListener('change', () => toggle(false));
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
    const small = matchMedia('(--at-sidebar)');
    const fit = () => { sidebar.open = !small.matches; };
    fit();
    small.addEventListener('change', fit);
  }
})();
