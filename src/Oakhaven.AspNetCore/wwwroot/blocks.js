// The page body: an ordered list of the blocks this page type allows.
(() => {
  const root = document.querySelector('#blocks');
  if (!root) return;
  const { Widgets } = JSON.parse(editor.dataset.catalog);
  const sources = JSON.parse(editor.dataset.sources);
  const allowed = Widgets.filter(w => JSON.parse(root.dataset.allowed).includes(w.Key));
  const input = root.querySelector('[name=body]');
  const list = root.querySelector('.block-list');
  const items = JSON.parse(input.value);
  const limit = 50;
  // Collapsed blocks stay collapsed when the list redraws and after a save reloads the page.
  const memory = 'collapsed-blocks:' + location.pathname;
  let collapsed = new Set();
  try { collapsed = new Set(JSON.parse(sessionStorage.getItem(memory)) ?? []); } catch { }

  // Tells collapsed blocks of one type apart.
  function excerpt(def, item) {
    const field = def.Fields.find(f => f.Input === 'text' && item.Values[f.Key]?.trim());
    return field ? item.Values[field.Key].trim() : '';
  }

  function element(tag, parent, text = '', style = '') {
    const el = document.createElement(tag);
    if (style) el.className = style;
    el.textContent = text;
    parent.append(el);
    return el;
  }

  function button(parent, text, action, disabled = false) {
    const el = element('button', parent, text);
    el.type = 'button';
    el.disabled = disabled;
    el.onclick = action;
    return el;
  }

  function sync() {
    input.value = JSON.stringify(items);
    changed();
  }

  function refresh(focus) {
    sync();
    render();
    if (focus) document.getElementById(focus)?.focus();
  }

  function render() {
    list.replaceChildren();
    if (!items.length) element('p', list, 'This page has no blocks yet. Add the first one below.', 'empty');
    items.forEach((item, index) => {
      const def = Widgets.find(w => w.Key === item.Type);
      const box = element('details', list, '', 'widget-card block-card');
      box.id = item.Id;
      box.tabIndex = -1;
      box.open = !collapsed.has(item.Id);
      const title = element('summary', box);
      element('strong', title, def.Label);
      const detail = element('small', title, excerpt(def, item));
      box.addEventListener('toggle', () => {
        detail.textContent = excerpt(def, item);
        if (box.open) collapsed.delete(item.Id); else collapsed.add(item.Id);
        try { sessionStorage.setItem(memory, JSON.stringify([...collapsed])); } catch { }
      });
      const bar = element('div', box, '', 'section-actions');
      const move = offset => {
        items.splice(index, 1);
        items.splice(index + offset, 0, item);
        refresh(item.Id);
      };
      button(bar, '↑ Up', () => move(-1), index === 0);
      button(bar, '↓ Down', () => move(1), index === items.length - 1);
      button(bar, 'Remove', () => {
        if (!confirm('Remove this ' + def.Label + ' block from the draft?')) return;
        items.splice(index, 1);
        refresh(items[Math.min(index, items.length - 1)]?.Id);
      });
      renderWidget(box, def, item, sources, sync);
    });

    const available = allowed.filter(w => !w.Maximum || items.filter(i => i.Type === w.Key).length < w.Maximum);
    if (items.length >= limit) {
      element('p', list, 'A page holds at most ' + limit + ' blocks.');
    } else if (available.length) {
      const row = element('div', list, '', 'section-picker');
      const choice = element('select', row);
      choice.setAttribute('aria-label', 'Block type');
      for (const w of available) choice.add(new Option(w.Label, w.Key));
      button(row, '+ Add block', () => {
        const def = available.find(w => w.Key === choice.value);
        const id = crypto.randomUUID();
        items.push({ Id: id, Type: def.Key, Version: def.Version, Values: {} });
        refresh(id);
      });
    }
  }

  render();
})();
