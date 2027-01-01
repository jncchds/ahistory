// How the page looks and whether the sidebar is folded: two facts about this browser, so they are
// kept in it. Not a module and loaded first, or a dark page would flash white on its way in.
(() => {
  const root = document.documentElement;
  const themes = ['system', 'light', 'dark'];
  const night = matchMedia('(prefers-color-scheme: dark)');
  const narrow = matchMedia('(max-width: 768px)');

  // Storage can be refused, and then the choice lasts as long as the page.
  const read = key => { try { return localStorage.getItem(key); } catch { return null; } };
  const keep = (key, value) => { try { localStorage.setItem(key, value); } catch { /* not kept */ } };

  let theme = themes.includes(read('ahistory.theme')) ? read('ahistory.theme') : 'system';
  let folded = narrow.matches || read('ahistory.sidebar') === '1';

  function apply() {
    root.dataset.theme = theme;
    root.classList.toggle('dark', theme === 'dark' || (theme === 'system' && night.matches));
    root.classList.toggle('folded', folded);
  }

  night.addEventListener('change', apply);

  document.addEventListener('click', event => {
    const target = event.target.closest('[data-do]');
    if (target?.dataset.do === 'theme') {
      theme = themes[(themes.indexOf(theme) + 1) % themes.length];
      keep('ahistory.theme', theme);
    } else if (target?.dataset.do === 'fold') {
      folded = !folded;
      if (!narrow.matches) keep('ahistory.sidebar', folded ? '1' : '0');
    } else if (narrow.matches && event.target.closest('.sidebar a')) {
      // On a phone the open sidebar covers the page that was just chosen.
      folded = true;
    } else {
      return;
    }
    apply();
  });

  document.addEventListener('submit', event => {
    if (narrow.matches && event.target.closest('.sidebar')) { folded = true; apply(); }
  });

  apply();
})();
