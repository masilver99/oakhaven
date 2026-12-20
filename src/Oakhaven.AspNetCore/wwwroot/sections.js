(() => {
  const root = document.querySelector('#sections');
  if (!root) return;
  const { Positions, Sections, Widgets } = JSON.parse(root.dataset.catalog);
  const sources = JSON.parse(root.dataset.sources);
  const input = root.querySelector('[name=sections]');
  const list = root.querySelector('#positions');
  const items = JSON.parse(input.value);
  const inherited = JSON.parse(root.dataset.inherited);
  const original = new Map(inherited.map(entry => [entry.Section.Id, entry]));
  const baseRank = Math.max(0, ...inherited.map(entry => entry.Rank));
  const rank = item => item.Rank ?? original.get(item.Id)?.Rank ?? baseRank + items.indexOf(item) + 1;

  function scope(box, item) {
    const label = element('label', box, 'Applies to');
    const choice = select(label, 'Applies to', [['branch', 'This page and descendants'],
      ['page', 'This page only']], item.Descendants ? 'branch' : 'page');
    choice.onchange = () => { item.Descendants = choice.value === 'branch'; sync(); changed(); };
  }

  function sourceLink(box, source) {
    const link = element('a', box, 'From ' + source.Title + ' · v' + source.Revision + ' ↗', 'source-link');
    link.href = '/admin/' + source.PageId;
    link.target = '_blank';
    link.rel = 'noopener';
  }

  function inheritedCard(group, source) {
    const item = source.Section;
    const def = Sections.find(s => s.Key === item.Type);
    const box = card(group, item, item.Label || def.Label, 'section-card inherited');
    sourceLink(box, source);
    element('p', box, [def.Label, ...item.Widgets.map(b => Widgets.find(w => w.Key === b.Type).Label)].join(' · '));
    const actions = element('div', box, '', 'section-actions');
    function override(hidden) {
      const copy = structuredClone(item);
      copy.Override = true;
      copy.Hidden = hidden;
      copy.Descendants = false;
      if (hidden) copy.Widgets = [];
      items.push(copy);
      refresh(copy.Id);
    }
    button(actions, 'Customize', () => override(false), items.length >= 50);
    button(actions, 'Hide', () => override(true), items.length >= 50);
  }

  function element(tag, parent, text = '', style = '') {
    const el = document.createElement(tag);
    if (style) el.className = style;
    el.textContent = text;
    parent.append(el);
    return el;
  }

  function select(parent, label, choices, value) {
    const el = element('select', parent);
    el.setAttribute('aria-label', label);
    for (const [key, name] of choices) el.add(new Option(name, key));
    if (value != null) el.value = value;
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
  }

  function refresh(id) {
    sync();
    render();
    changed();
    if (id) document.getElementById(id)?.focus();
  }

  function controls(parent, item, siblings, all, kind) {
    const index = siblings.indexOf(item);
    const bar = element('div', parent, '', 'section-actions');
    function move(offset) {
      const a = all.indexOf(item), b = all.indexOf(siblings[index + offset]);
      if (all === items) {
        const target = index + offset;
        const neighbor = siblings[target + offset];
        const edge = rank(siblings[target]);
        item.Rank = neighbor ? (edge + rank(neighbor)) / 2 : edge + offset;
      } else {
        [all[a], all[b]] = [all[b], all[a]];
      }
      refresh(item.Id);
    }
    button(bar, '↑ Up', () => move(-1), index === 0);
    button(bar, '↓ Down', () => move(1), index === siblings.length - 1);
    if (all === items && item.Override) return;
    button(bar, 'Remove', () => {
      if (!confirm('Remove this ' + kind + ' from the draft?')) return;
      all.splice(all.indexOf(item), 1);
      refresh();
    });
  }

  function picker(parent, kind, options, add) {
    const row = element('div', parent, '', 'section-picker');
    const choice = select(row, kind + ' type', options.map(o => [o.Key, o.Label]));
    button(row, '+ Add ' + kind, () => add(options.find(o => o.Key === choice.value)));
  }

  function card(parent, item, title, style) {
    const el = element('div', parent, '', style);
    el.id = item.Id;
    el.tabIndex = -1;
    element('strong', el, title);
    return el;
  }

  function widget(parent, section, item) {
    const def = Widgets.find(w => w.Key === item.Type);
    const box = card(parent, item, def.Label, 'widget-card');
    controls(box, item, section.Widgets, section.Widgets, 'widget');
    if (def.SourceType) {
      const choices = sources.filter(s => s.Type === def.SourceType)
        .map(s => [s.Id, s.Title + ' (#' + s.Id + ')']);
      choices.unshift(['', 'Choose published content']);
      const label = element('label', box, 'Published source *');
      const source = select(label, 'Published source', choices, item.SourceId);
      source.onchange = () => { item.SourceId = Number(source.value) || null; sync(); changed(); };
      if (choices.length === 1) element('p', box, 'Publish a ' + def.Label + ' in the content tree first.');
    }
    const groups = new Set(def.Fields.map(f => f.Group));
    for (const group of groups) {
      const parent = groups.size === 1 ? box : element('details', box, '', 'widget-group');
      if (parent !== box) {
        element('summary', parent, group);
        parent.open = true;
      }
      for (const f of def.Fields.filter(f => f.Group === group))
        renderField(parent, f, Object.hasOwn(item.Values, f.Key) ? item.Values[f.Key] : '',
          value => { item.Values[f.Key] = value; sync(); changed(); });
    }
  }

  function section(parent, item, siblings) {
    const def = Sections.find(s => s.Key === item.Type);
    const box = card(parent, item, def.Label, 'section-card');
    const source = original.get(item.Id);
    if (item.Override) {
      if (source) sourceLink(box, source);
      else element('p', box, 'Source no longer active. Review this local change.');
      element('p', box, item.Hidden ? 'Hidden · ' + item.Label : 'Customized here');
      button(box, item.Hidden ? 'Restore' : 'Restore inheritance', () => {
        if (!item.Hidden && !confirm('Discard this customization and follow the published source?')) return;
        items.splice(items.indexOf(item), 1);
        refresh(item.Id);
      });
    }
    scope(box, item);
    if (item.Hidden) return;
    controls(box, item, siblings, items, 'section and its widgets');
    const editorLabel = element('input', element('label', box, 'Editor label'));
    editorLabel.maxLength = 90;
    editorLabel.value = item.Label;
    editorLabel.oninput = () => { item.Label = editorLabel.value; sync(); };
    const label = element('label', box, 'Position');
    const position = select(label, 'Position', Positions.map(p => [p.Key, p.Label]), item.Position);
    position.onchange = () => {
      item.Position = position.value;
      item.Rank = Math.max(0, ...items.map(rank), baseRank) + 1;
      refresh(item.Id);
    };
    element('small', box, 'Widgets · ' + item.Widgets.length + ' of ' + def.Maximum);
    for (const block of item.Widgets) widget(box, item, block);
    const available = Widgets.filter(w => def.Widgets.includes(w.Key) &&
      (!w.Maximum || item.Widgets.filter(b => b.Type === w.Key).length < w.Maximum));
    if (item.Widgets.length < def.Maximum && available.length) {
      picker(box, 'widget', available, w => {
        const id = crypto.randomUUID();
        item.Widgets.push({ Id: id, Type: w.Key, Version: w.Version, Values: {} });
        refresh(id);
      });
    }
  }

  function render() {
    list.replaceChildren();
    for (const p of Positions) {
      const group = element('div', list, '', 'position');
      const entries = [...inherited.map(entry => entry.Section).filter(s => !items.some(i => i.Id === s.Id)), ...items]
        .filter(s => s.Position === p.Key)
        .sort((a, b) => rank(a) - rank(b) || a.Id.localeCompare(b.Id));
      element('h3', group, p.Label);
      for (const item of entries) {
        if (items.includes(item)) section(group, item, entries.filter(s => !s.Hidden));
        else inheritedCard(group, original.get(item.Id));
      }
      if (items.length < 50) picker(group, 'section', Sections, def => {
        const id = crypto.randomUUID();
        items.push({ Id: id, Type: def.Key, Version: def.Version, Position: p.Key, Label: '', Widgets: [], Descendants: true, Rank: Math.max(baseRank, ...items.map(rank)) + 1 });
        refresh(id);
      });
    }
  }

  let confirmed = false;
  editor.addEventListener('submit', async event => {
    const submitter = event.submitter;
    if (confirmed || !['publish', 'layout'].includes(submitter?.value)) return;
    event.preventDefault();
    const data = new FormData(editor);
    data.set('operation', 'impact');
    submitter.disabled = true;
    try {
      const response = await fetch(editor.action, { method: 'POST', body: data });
      if (!response.ok) throw Error();
      const paths = await response.json();
      if (paths.length && !confirm('This release also changes these published pages:\n' +
          paths.join('\n') + '\n\nContinue?')) return;
      confirmed = true;
      submitter.disabled = false;
      editor.requestSubmit(submitter);
    } catch {
      alert('Could not check affected pages. Please try again.');
    } finally {
      confirmed = false;
      submitter.disabled = false;
    }
  });

  render();
})();
