// Search dialog for every admin screen: Ctrl+K, Cmd+K or the header button.
(() => {
  const dialog = document.querySelector('#admin-search');
  const opener = document.querySelector('#admin-search-open');
  const input = dialog.querySelector('input');
  const results = dialog.querySelector('[role=listbox]');
  const status = dialog.querySelector('[role=status]');
  const recentKey = 'oakhaven.recent.' + dialog.dataset.user;
  let options = [], active = -1, timer, request;
  let shown = null;      // The query the visible results answer.
  let pending = null;    // Enter pressed before its results arrived.

  if (/Mac|iPhone|iPad/.test(navigator.platform)) opener.querySelector('kbd').textContent = '⌘K';

  // Recent items are a convenience of this browser, so failures to read or store them are ignored.
  function recent() {
    try {
      const items = JSON.parse(localStorage.getItem(recentKey));
      return Array.isArray(items) ? items.filter(i => typeof i?.title === 'string' && /^\/admin(?![^/?#])/.test(i.url)).slice(0, 5) : [];
    } catch { return []; }
  }
  function remember(hit) {
    try {
      localStorage.setItem(recentKey, JSON.stringify([hit, ...recent().filter(i => i.url !== hit.url)].slice(0, 5)));
    } catch { }
  }

  function highlight(host, text, terms) {
    if (!terms.length) { host.append(text); return; }
    const pattern = new RegExp('(' + terms.map(t => t.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('|') + ')', 'gi');
    text.split(pattern).forEach((part, index) => {
      if (index % 2) {
        const mark = document.createElement('mark');
        mark.textContent = part;
        host.append(mark);
      } else host.append(part);
    });
  }

  function select(index) {
    options[active]?.setAttribute('aria-selected', 'false');
    active = index;
    const option = options[active];
    if (!option) { input.removeAttribute('aria-activedescendant'); return; }
    option.setAttribute('aria-selected', 'true');
    input.setAttribute('aria-activedescendant', option.id);
    option.scrollIntoView({block: 'nearest'});
  }

  function draw(groups, query) {
    // Longest first, so "matches" is not highlighted as only "match".
    const terms = query.split(/\s+/).filter(Boolean).sort((a, b) => b.length - a.length);
    options = [];
    active = -1;
    results.replaceChildren(...groups.map((group, index) => {
      const box = document.createElement('div');
      box.setAttribute('role', 'group');
      const heading = document.createElement('div');
      heading.className = 'search-heading';
      heading.id = 'admin-search-group-' + index;
      heading.textContent = group.total > group.hits.length ? `${group.kind} · first ${group.hits.length} of ${group.total}` : group.kind;
      box.setAttribute('aria-labelledby', heading.id);
      box.append(heading);
      for (const hit of group.hits) {
        const link = document.createElement('a');
        link.className = 'search-hit';
        link.id = 'admin-search-option-' + options.length;
        link.href = hit.url;
        link.tabIndex = -1;
        link.setAttribute('role', 'option');
        link.setAttribute('aria-selected', 'false');
        highlight(link, hit.title, terms);
        if (hit.detail) {
          const detail = document.createElement('small');
          highlight(detail, hit.detail, terms);
          link.append(detail);
        }
        link.addEventListener('click', event => follow(event, hit));
        options.push(link);
        box.append(link);
      }
      return box;
    }));
    results.scrollTop = 0;
    input.setAttribute('aria-expanded', String(options.length > 0));
    select(options.length ? 0 : -1);
  }

  function follow(event, hit) {
    const elsewhere = event.ctrlKey || event.metaKey || event.shiftKey;
    if (!elsewhere && document.querySelector('#state')?.textContent === 'Unsaved changes' &&
        !confirm('Unsaved changes will be lost. Continue?')) {
      event.preventDefault();
      return;
    }
    remember({title: hit.title, url: hit.url, detail: hit.detail});
    if (!elsewhere) dialog.close();
  }

  function openActive(modifiers) {
    options[active]?.dispatchEvent(new MouseEvent('click', {bubbles: true, cancelable: true, view: window, ...modifiers}));
  }

  async function search() {
    clearTimeout(timer);
    request?.abort();
    const query = input.value.trim();
    const current = request = new AbortController();
    const slow = setTimeout(() => { status.textContent = 'Searching…'; }, 300);
    const fail = message => {
      pending = null;
      shown = null;
      draw([], '');
      status.textContent = message;
    };
    try {
      const response = await fetch(dialog.dataset.url + '?q=' + encodeURIComponent(query), {signal: current.signal});
      if (response.status === 401) return fail('Your session ended. Reload the page to sign in again.');
      if (!response.ok) throw Error();
      let groups = await response.json();
      if (current.signal.aborted) return;
      if (!query && recent().length) {
        const items = recent();
        groups = [{kind: 'Recent', hits: items, total: items.length}, ...groups];
      }
      draw(groups, query);
      shown = query;
      status.textContent = !query ? '' : options.length ? `${options.length} result${options.length === 1 ? '' : 's'}`
        : `Nothing matches “${query}”. Search looks at titles, addresses, types and setting names.`;
      if (pending) {
        const modifiers = pending;
        pending = null;
        openActive(modifiers);
      }
    } catch {
      if (!current.signal.aborted) fail('Search is unavailable. Try again.');
    } finally {
      clearTimeout(slow);
    }
  }

  function open() {
    if (dialog.open) { input.select(); return; }
    if (document.querySelector('dialog[open]')) return; // Another dialog, such as the image picker, has the screen.
    input.value = '';
    status.textContent = '';
    draw([], '');
    dialog.showModal();
    input.focus();
    search();
  }

  function shortcut(event) {
    if (event.key.toLowerCase() !== 'k' || event.ctrlKey === event.metaKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    open();
  }

  opener.addEventListener('click', open);
  document.addEventListener('keydown', shortcut);
  // Keys pressed inside the editor's preview never reach this document.
  const preview = document.querySelector('.preview iframe');
  function watchPreview() {
    try { preview.contentWindow.addEventListener('keydown', shortcut); } catch { }
  }
  if (preview) {
    preview.addEventListener('load', watchPreview);
    watchPreview();
  }

  dialog.querySelector('.search-close').addEventListener('click', () => dialog.close());
  dialog.addEventListener('click', event => { if (event.target === dialog) dialog.close(); });
  dialog.addEventListener('close', () => {
    clearTimeout(timer);
    request?.abort();
    pending = null;
  });
  input.addEventListener('input', () => {
    clearTimeout(timer);
    pending = null;
    timer = setTimeout(search, 150);
  });
  input.addEventListener('keydown', event => {
    if (event.isComposing) return;
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      if (options.length) select((active + (event.key === 'ArrowDown' ? 1 : -1) + options.length) % options.length);
    } else if (event.key === 'Enter') {
      event.preventDefault();
      const modifiers = {ctrlKey: event.ctrlKey, metaKey: event.metaKey};
      if (shown === input.value.trim()) openActive(modifiers);
      else {
        pending = modifiers;
        search();
      }
    } else if (event.key === 'Escape') {
      // A search input would otherwise use the first Escape to clear itself.
      event.preventDefault();
      dialog.close();
    }
  });
})();
