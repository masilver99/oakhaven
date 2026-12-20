const fieldTargets = JSON.parse(document.querySelector('#editor').dataset.targets);

function renderField(parent, field, value, update) {
  function add(tag, host, text = '') {
    const el = document.createElement(tag);
    el.textContent = text;
    host.append(el);
    return el;
  }

  const title = field.Label + (field.Required ? ' *' : '');
  if (field.Children) {
    const group = add('fieldset', parent);
    group.className = 'repeater';
    add('legend', group, title);
    if (field.Hint) add('small', group, field.Hint);
    let rows;
    try {
      rows = JSON.parse(value || '[]');
      if (!Array.isArray(rows) || rows.some(row => !row?.Values)) throw Error();
    } catch {
      add('p', group, 'Invalid group data. Reload the saved revision.');
      return;
    }
    const body = add('div', group);
    const commit = () => update(rows.length ? JSON.stringify(rows) : '');
    function button(host, text, action, disabled = false) {
      const btn = add('button', host, text);
      btn.type = 'button';
      btn.disabled = disabled;
      btn.onclick = () => {
        if (action() === false) return;
        commit();
        draw();
      };
    }
    function draw() {
      body.replaceChildren();
      rows.forEach((row, index) => {
        const box = add('div', body);
        box.className = 'repeat-row';
        const bar = add('div', box);
        bar.className = 'section-actions';
        add('strong', bar, '#' + (index + 1));
        function move(to) {
          rows.splice(index, 1);
          rows.splice(to, 0, row);
        }
        button(bar, '↑ Up', () => move(index - 1), !index);
        button(bar, '↓ Down', () => move(index + 1), index === rows.length - 1);
        button(bar, 'Remove', () => confirm('Remove this row?') && rows.splice(index, 1));
        for (const child of field.Children) {
          const current = Object.hasOwn(row.Values, child.Key) ? row.Values[child.Key] : '';
          renderField(box, child, current, next => { row.Values[child.Key] = next; commit(); });
        }
      });
      button(body, '+ Add row', () => rows.push({Id: crypto.randomUUID(), Values: {}}),
        rows.length >= (field.MaxRows ?? 50));
    }
    draw();
    return;
  }

  const label = add('label', parent, title);
  if (field.Hint) add('small', label, field.Hint);
  if (field.Choices || field.TargetType || field.Input === 'link') {
    const select = add('select', label);
    select.add(new Option('Unspecified', ''));
    if (field.Choices) {
      for (const option of field.Choices) select.add(new Option(option.Label, option.Key));
    } else {
      for (const target of fieldTargets) {
        if (field.TargetType ? target.Type !== field.TargetType : !target.Path) continue;
        select.add(new Option(target.Title + ' · ' + (target.Path || '#' + target.Id),
          (field.TargetType ? '' : 'page:') + target.Id));
      }
    }
    if (field.Input === 'link') {
      select.add(new Option('External address', 'external'));
      const external = add('label', parent, 'External address');
      const url = add('input', external);
      url.type = 'url';
      const outside = value && !value.startsWith('page:');
      url.value = outside ? value : '';
      select.value = outside ? 'external' : value;
      function toggle() {
        external.hidden = url.disabled = select.value !== 'external';
      }
      toggle();
      select.onchange = () => { toggle(); update(url.disabled ? select.value : url.value); };
      url.oninput = () => update(url.value);
    } else {
      select.value = value;
      select.onchange = () => update(select.value);
    }
    if (select.selectedIndex < 0) select.add(new Option('Unavailable target', value, false, true));
    return;
  }

  const input = add(field.Editor === 'textarea' ? 'textarea' : 'input', label);
  if (field.Editor !== 'textarea') input.type = field.Editor;
  if (field.Input === 'decimal') input.step = 'any';
  input.maxLength = 10000;
  input.value = value;
  input.oninput = () => update(input.value);
}

for (const host of document.querySelectorAll('div[data-structured]')) {
  const input = host.querySelector('input');
  renderField(host, JSON.parse(host.dataset.structured), input.value, value => {
    input.value = value;
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
}
