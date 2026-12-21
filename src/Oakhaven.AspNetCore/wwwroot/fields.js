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

  if (field.Input === 'richtext') {
    renderRichText(parent, field, title, value, update);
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

// The fields of one placed widget, used for page body blocks and layout section widgets alike.
function renderWidget(box, def, item, sources, changed) {
  function add(tag, host, text = '') {
    const el = document.createElement(tag);
    el.textContent = text;
    host.append(el);
    return el;
  }
  if (def.SourceType) {
    const label = add('label', box, 'Published source *');
    const source = add('select', label);
    source.setAttribute('aria-label', 'Published source');
    source.add(new Option('Choose published content', ''));
    for (const s of sources.filter(s => s.Type === def.SourceType)) source.add(new Option(s.Title + ' (#' + s.Id + ')', s.Id));
    source.value = item.SourceId ?? '';
    source.onchange = () => { item.SourceId = Number(source.value) || null; changed(); };
    if (source.options.length === 1) add('p', box, 'Publish a ' + def.Label + ' in the content tree first.');
  }
  const groups = new Set(def.Fields.map(f => f.Group));
  for (const group of groups) {
    let host = box;
    if (groups.size > 1) {
      host = add('details', box);
      host.className = 'widget-group';
      host.open = true;
      add('summary', host, group);
    }
    for (const f of def.Fields.filter(f => f.Group === group))
      renderField(host, f, Object.hasOwn(item.Values, f.Key) ? item.Values[f.Key] : '',
        value => { item.Values[f.Key] = value; changed(); });
  }
}

for (const host of document.querySelectorAll('div[data-structured]')) {
  const input = host.querySelector('input');
  renderField(host, JSON.parse(host.dataset.structured), input.value, value => {
    input.value = value;
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
}

// Rich text is stored as a strict HTML subset that the server validates (see RichText.cs). The browser's own editing
// markup, and anything pasted, is rewritten into that subset before it is stored.
const richText = (() => {
  const blocks = { P: 'p', DIV: 'p', BLOCKQUOTE: 'p', PRE: 'p', H1: 'h3', H2: 'h3', H3: 'h3', H4: 'h4', H5: 'h4', H6: 'h4' };
  const lists = new Set(['UL', 'OL']);
  const inlines = { STRONG: 'strong', B: 'strong', EM: 'em', I: 'em' };
  const skipped = new Set(['SCRIPT', 'STYLE', 'TEMPLATE', 'IFRAME', 'OBJECT', 'EMBED', 'NOSCRIPT', 'TITLE', 'META', 'LINK', 'svg', 'math']);
  const escape = text => text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  const trimBreaks = html => html.replace(/^(?:<br>|\s)+|(?:<br>|\s)+$/g, '');
  const isEmpty = html => !html.replace(/<[^>]*>/g, '').replace(/&nbsp;|\u00a0/g, '').trim();

  function isLink(href) {
    if (/^page:[1-9][0-9]*$/.test(href)) return true;
    if (/^mailto:[^\s@/?#"<>]+@[^\s@/?#"<>]+\.[^\s@/?#"<>]+$/i.test(href)) return true;
    if (!/^https?:\/\/[\x21-\x7e]+$/i.test(href) || /["<>]/.test(href)) return false;
    try { return !!new URL(href).host; } catch { return false; }
  }

  function inline(node, inLink) {
    let html = '';
    for (const child of node.childNodes) html += inlineNode(child, inLink);
    return html;
  }

  function inlineNode(node, inLink) {
    if (node.nodeType === Node.TEXT_NODE) return escape(node.data.replace(/[\r\n\t]+/g, ' '));
    if (node.nodeType !== Node.ELEMENT_NODE || skipped.has(node.nodeName)) return '';
    const tag = node.nodeName;
    if (tag === 'BR') return '<br>';
    if (inlines[tag]) {
      const inner = inline(node, inLink);
      return isEmpty(inner) ? inner : `<${inlines[tag]}>${inner}</${inlines[tag]}>`;
    }
    if (tag === 'A') {
      const href = node.getAttribute('href') ?? '';
      const inner = inline(node, true);
      if (inLink || !isLink(href) || isEmpty(inner)) return inner;
      return `<a href="${href.replace(/&/g, '&amp;')}">${inner}</a>`;
    }
    // A block inside running text becomes a line of that text.
    if (blocks[tag] || lists.has(tag) || tag === 'LI') {
      const inner = trimBreaks(inline(node, inLink));
      return isEmpty(inner) ? '' : inner + '<br>';
    }
    return inline(node, inLink);
  }

  function list(node) {
    const tag = node.nodeName.toLowerCase();
    let items = '';
    for (const child of node.childNodes) {
      if (child.nodeType === Node.TEXT_NODE) {
        if (child.data.trim()) items += `<li>${escape(child.data.trim())}</li>`;
      } else if (child.nodeType === Node.ELEMENT_NODE && lists.has(child.nodeName)) {
        // Browsers indent by placing a list directly in a list. Attach it to the item above.
        const nested = list(child);
        if (nested) items = items.endsWith('</li>') ? items.slice(0, -5) + nested + '</li>' : items + `<li>${nested}</li>`;
      } else if (child.nodeType === Node.ELEMENT_NODE && !skipped.has(child.nodeName)) {
        let html = '';
        for (const part of child.childNodes)
          html = part.nodeType === Node.ELEMENT_NODE && lists.has(part.nodeName)
            ? trimBreaks(html) + list(part) : html + inlineNode(part, false);
        html = trimBreaks(html);
        if (!isEmpty(html)) items += `<li>${html}</li>`;
      }
    }
    return items ? `<${tag}>${items}</${tag}>` : '';
  }

  function serialize(root) {
    let html = '', pending = '';
    const flush = () => {
      const text = trimBreaks(pending);
      if (!isEmpty(text)) html += `<p>${text}</p>`;
      pending = '';
    };
    for (const node of root.childNodes) {
      const tag = node.nodeType === Node.ELEMENT_NODE ? node.nodeName : '';
      if (skipped.has(tag)) continue;
      if (blocks[tag] && [...node.children].some(c => blocks[c.nodeName] || lists.has(c.nodeName))) {
        flush();
        html += serialize(node);
      } else if (blocks[tag] || tag === 'LI') {
        flush();
        const text = trimBreaks(inline(node, false));
        const name = blocks[tag] ?? 'p';
        if (!isEmpty(text)) html += `<${name}>${text}</${name}>`;
      } else if (lists.has(tag)) {
        flush();
        html += list(node);
      } else if (tag === 'BR') {
        flush();
      } else {
        pending += inlineNode(node, false);
      }
    }
    flush();
    return html;
  }

  // Template content is inert: nothing in it runs or loads while it is read.
  function clean(html) {
    const template = document.createElement('template');
    template.innerHTML = html;
    return serialize(template.content);
  }

  return { clean, serialize, isLink };
})();

function renderRichText(parent, field, title, value, update) {
  function add(tag, host, text = '') {
    const el = document.createElement(tag);
    el.textContent = text;
    host.append(el);
    return el;
  }
  const box = add('div', parent);
  box.className = 'richtext';
  const name = add('span', box, title);
  name.id = 'richtext-' + crypto.randomUUID();
  if (field.Hint) add('small', box, field.Hint);
  const bar = add('div', box);
  bar.className = 'richtext-tools';
  bar.setAttribute('role', 'toolbar');
  bar.setAttribute('aria-label', field.Label + ' formatting');
  const area = add('div', box);
  area.className = 'richtext-area';
  area.setAttribute('role', 'textbox');
  area.setAttribute('aria-multiline', 'true');
  area.setAttribute('aria-labelledby', name.id);
  area.innerHTML = richText.clean(value);
  const locked = !!parent.closest('fieldset:disabled');
  area.contentEditable = locked ? 'false' : 'true';

  let stored = richText.serialize(area);
  function commit() {
    const next = richText.serialize(area);
    if (next === stored) return;
    stored = next;
    update(next);
  }

  function command(text, label, action, shortcut) {
    const button = add('button', bar, text);
    button.type = 'button';
    button.title = shortcut ? `${label} (${shortcut})` : label;
    button.setAttribute('aria-label', label);
    button.disabled = locked;
    // Keep the editor's selection while the button is pressed.
    button.onmousedown = event => event.preventDefault();
    button.onclick = () => { area.focus(); action(); commit(); };
    return button;
  }
  const exec = (name, argument) => document.execCommand(name, false, argument);
  command('B', 'Bold', () => exec('bold'), 'Ctrl+B').classList.add('bold');
  command('I', 'Italic', () => exec('italic'), 'Ctrl+I').classList.add('italic');
  command('Heading', 'Heading', () => exec('formatBlock', '<h3>'));
  command('Subheading', 'Subheading', () => exec('formatBlock', '<h4>'));
  command('Paragraph', 'Paragraph', () => exec('formatBlock', '<p>'));
  command('• List', 'Bulleted list', () => exec('insertUnorderedList'));
  command('1. List', 'Numbered list', () => exec('insertOrderedList'));
  command('Link', 'Link', openLink, 'Ctrl+K');
  command('Unlink', 'Remove link', () => exec('unlink'));

  // Links choose a published page, which follows the page when it moves, or a web or email address.
  const panel = add('div', box);
  panel.className = 'richtext-link';
  panel.hidden = true;
  const targetLabel = add('label', panel, 'Link to');
  const target = add('select', targetLabel);
  target.add(new Option('Web or email address', 'external'));
  for (const page of fieldTargets.filter(t => t.Path))
    target.add(new Option(page.Title + ' · ' + page.Path, 'page:' + page.Id));
  const addressLabel = add('label', panel, 'Address');
  const address = add('input', addressLabel);
  address.type = 'text';
  address.placeholder = 'https://… or mailto:…';
  const apply = add('button', panel, 'Apply link');
  apply.type = 'button';
  const cancel = add('button', panel, 'Cancel');
  cancel.type = 'button';
  const message = add('small', panel);
  let range = null;
  target.onchange = () => { addressLabel.hidden = target.value !== 'external'; };

  function openLink() {
    const selection = getSelection();
    if (!selection.rangeCount || !area.contains(selection.anchorNode) || selection.isCollapsed) {
      alert('Select the text to link first.');
      return;
    }
    range = selection.getRangeAt(0).cloneRange();
    const current = (selection.anchorNode.nodeType === Node.ELEMENT_NODE
      ? selection.anchorNode : selection.anchorNode.parentElement).closest('a')?.getAttribute('href') ?? '';
    const page = [...target.options].some(o => o.value === current);
    target.value = page ? current : 'external';
    address.value = page ? '' : current;
    target.onchange();
    message.textContent = '';
    panel.hidden = false;
    (page ? target : address).focus();
  }
  function closeLink() {
    panel.hidden = true;
    range = null;
    area.focus();
  }
  apply.onclick = () => {
    let href = target.value === 'external' ? address.value.trim() : target.value;
    if (/^[^\s@:/]+@[^\s@/]+\.[^\s@/]+$/.test(href)) href = 'mailto:' + href;
    if (!richText.isLink(href)) {
      message.textContent = 'Enter an address that starts with https://, http:// or mailto:.';
      address.focus();
      return;
    }
    area.focus();
    const selection = getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
    exec('createLink', href);
    commit();
    closeLink();
  };
  cancel.onclick = closeLink;
  panel.onkeydown = event => {
    if (event.key === 'Escape') { event.preventDefault(); closeLink(); }
    if (event.key === 'Enter') { event.preventDefault(); apply.click(); }
  };

  area.onkeydown = event => {
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
      event.preventDefault();
      openLink();
    }
  };
  area.onfocus = () => exec('defaultParagraphSeparator', 'p');
  area.oninput = commit;
  // Pasted content keeps its structure and basic formatting, and nothing else.
  area.onpaste = event => {
    event.preventDefault();
    const data = event.clipboardData;
    const html = data.getData('text/html');
    if (html) {
      const clean = richText.clean(html);
      // Text pasted into a line joins it, keeping the spaces that a stored paragraph would drop at its edges.
      const single = /^<p>((?:(?!<\/?(?:p|h3|h4|ul|ol)>).)*)<\/p>$/s.exec(clean);
      const selection = getSelection();
      if (single && selection.rangeCount) {
        // insertHTML trims edge spaces, so place the cleaned nodes directly.
        const plain = data.getData('text/plain');
        const template = document.createElement('template');
        template.innerHTML = (/^\s/.test(plain) ? ' ' : '') + single[1] + (/\s$/.test(plain) ? ' ' : '');
        const range = selection.getRangeAt(0);
        range.deleteContents();
        const last = template.content.lastChild;
        range.insertNode(template.content);
        if (last) {
          range.setStartAfter(last);
          range.collapse(true);
          selection.removeAllRanges();
          selection.addRange(range);
        }
      } else exec('insertHTML', clean);
    }
    else exec('insertText', data.getData('text/plain'));
    commit();
  };
  // Show what will be stored once the editor is left.
  area.onblur = event => {
    commit();
    // Moving to the toolbar or the link panel keeps the selection those controls act on.
    if (!box.contains(event.relatedTarget) && area.innerHTML !== stored) area.innerHTML = stored;
  };
}
