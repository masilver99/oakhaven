const $ = s => document.querySelector(s);
const editor = $('#editor'), frame = $('iframe');
const parentSelect = $('.create [name=parent]'), typeSelect = $('.create [name=type]');
function updateCreation() {
  const allowed = parentSelect.selectedOptions[0].dataset.types.split(' ');
  for (const option of typeSelect.options)
    option.disabled = option.hidden = !allowed.includes(option.value);
  if (!allowed.includes(typeSelect.value))
    typeSelect.value = [...typeSelect.options].find(o => !o.disabled)?.value ?? '';
  const routed = typeSelect.selectedOptions[0]?.dataset.routed === 'yes';
  $('#segment').hidden = $('#segment input').disabled = !routed;
  $('.create button').disabled = !typeSelect.value;
}
parentSelect.onchange = typeSelect.onchange = updateCreation;
updateCreation();

let timer, request;
function selectTab(tab) {
  document.querySelectorAll('[data-tab]').forEach(b => b.classList.toggle('active',b.dataset.tab===tab));
  document.querySelectorAll('[data-panel]').forEach(p => p.hidden=p.dataset.panel!==tab);
  $('.work').classList.toggle('wide',tab==='Preview');
  sessionStorage.setItem(location.pathname,tab);
}
document.querySelectorAll('[data-tab]').forEach(b=>b.onclick=()=>selectTab(b.dataset.tab));
selectTab(!frame ? 'Properties' :
  $('[role=alert]')?.dataset.panelError || sessionStorage.getItem(location.pathname) || 'Properties');

// Reveal the first invalid control before the browser tries to focus it.
editor.addEventListener('invalid', event => {
  const control = event.target;
  if (control !== editor.querySelector(':invalid')) return;
  const panel = control.closest('[data-panel]');
  if (panel) selectTab(panel.dataset.panel);
  if ($('#filter')?.value) {
    $('#filter').value = '';
    $('#filter').dispatchEvent(new Event('input'));
  }
  for (let el = control.parentElement; el !== editor; el = el.parentElement)
    if (el.tagName === 'DETAILS') el.open = true;
}, true);

async function preview(live=false) {
  clearTimeout(timer);
  request?.abort();
  $('#draft').classList.toggle('active',!live);
  $('#live')?.classList.toggle('active',live);
  if(live) {
    frame.removeAttribute('srcdoc');
    frame.src=$('#live').dataset.url;
    return;
  }
  request=new AbortController();
  const data=new FormData(editor);
  data.set('operation','preview');
  try {
    const response=await fetch(editor.action,{method:'POST',body:data,signal:request.signal});
    if(response.status===422) {
      const message = document.createElement('p');
      message.textContent = (await response.json()).error;
      frame.srcdoc = message.outerHTML;
      return;
    }
    if(!response.ok) throw Error();
    frame.srcdoc=await response.text();
  } catch(error) {
    if(error.name!=='AbortError') frame.srcdoc='<p>Preview unavailable. Reload the editor.</p>';
  }
}
function changed() {
  $('#state').textContent='Unsaved changes';
  if (!frame) return;
  clearTimeout(timer);
  timer=setTimeout(()=>preview(),220);
}
if(frame) $('#draft').onclick=()=>preview();
if($('#live')) $('#live').onclick=()=>preview(true);
editor.oninput=e=>{
  if(e.target.id==='sample') preview();
  else if(e.target.id!=='filter') changed();
};
if($('#filter')) $('#filter').oninput=e=>{
  const query=e.target.value.trim().toLowerCase();
  for(const group of document.querySelectorAll('.group')){
    const labels=[...group.querySelectorAll('[data-label]')];
    labels.forEach(l=>l.hidden=!l.dataset.label.toLowerCase().includes(query));
    group.hidden=labels.every(l=>l.hidden);
    if(query)group.open=true;
  }
};
if(frame) $('#add').onclick=()=>{
  $('#blocks').append($('#new').content.cloneNode(true));
  $('#blocks').lastElementChild.querySelector('input').focus();
  changed();
};
if(frame) $('#blocks').onclick=e=>{
  const action=e.target.dataset.move, block=e.target.closest('fieldset');
  if(!action)return;
  if(action==='remove')block.remove();
  if(action==='up'&&block.previousElementSibling)block.previousElementSibling.before(block);
  if(action==='down'&&block.nextElementSibling)block.nextElementSibling.after(block);
  changed();
};
// Destructive buttons ask first. Unsaved edits are discarded by the move, so say so when there are any.
document.addEventListener('click', e => {
  const button = e.target.closest('[data-confirm]');
  if (!button) return;
  const unsaved = $('#state')?.textContent === 'Unsaved changes' ? '\n\nUnsaved changes will be lost.' : '';
  if (!confirm(button.dataset.confirm + unsaved)) e.preventDefault();
});
editor.onkeydown=e=>{if(e.key==='Enter'&&e.target.tagName==='INPUT')e.preventDefault()};
setTimeout(()=>$('output')?.remove(),3000);
if(frame) preview();
// Content tree row menus: one open at a time, closed by Escape or a click elsewhere.
const menus = [...document.querySelectorAll('.row-menu')];
const closeMenus = except => menus.forEach(m => { if (m !== except) m.open = false; });
menus.forEach(m => m.addEventListener('toggle', () => m.open && closeMenus(m)));
document.addEventListener('click', e => { if (!e.target.closest('.row-menu')) closeMenus(); });
document.addEventListener('keydown', e => {
  if (e.key !== 'Escape') return;
  const open = menus.find(m => m.open);
  if (open) { open.open = false; open.querySelector('summary').focus(); }
});
// "Add child/sibling page" opens the Add content form with that parent chosen.
document.addEventListener('click', e => {
  const button = e.target.closest('[data-add-parent]');
  if (!button) return;
  closeMenus();
  parentSelect.value = button.dataset.addParent;
  updateCreation();
  const create = $('.create');
  create.open = true;
  create.scrollIntoView({block: 'nearest'});
  create.querySelector('[name=title]').focus();
});
// Unsaved edits on the open page are lost when a menu action reloads the editor.
document.addEventListener('submit', e => {
  if (!e.target.closest('.row-menu') || e.defaultPrevented) return;
  if (e.submitter?.dataset.confirm) return; // Already asked, with the unsaved warning.
  if ($('#state')?.textContent === 'Unsaved changes' && !confirm('Unsaved changes will be lost. Continue?'))
    e.preventDefault();
});

// "Move to…" opens the Location panel of the page's editor.
function revealMove() {
  if (location.hash !== '#move') return;
  const panel = $('details.location');
  if (!panel) return;
  selectTab('Properties');
  panel.open = true;
  panel.scrollIntoView({block: 'center'});
  panel.querySelector('select').focus();
  history.replaceState(null, '', location.pathname + location.search);
}
revealMove();
window.addEventListener('hashchange', revealMove);

// Drag a page onto another page to move it, and its descendants, beneath that page.
const hint = $('.drag-hint');
const rows = new Map([...document.querySelectorAll('.tree-row')].map(r => [r.dataset.id, r]));
let dragged = null;
function dropProblem(source, target) {
  if (target === source) return 'Drop it on a different page.';
  for (let row = target; row; row = rows.get(row.dataset.parent))
    if (row === source) return 'A page cannot move inside itself or its descendants.';
  if (target.dataset.id === source.dataset.parent) return `It is already under “${target.dataset.title}”.`;
  if (!target.dataset.types.split(' ').includes(source.dataset.type))
    return `“${target.dataset.title}” cannot contain this kind of ${source.dataset.routed === 'yes' ? 'page' : 'content'}.`;
  if (source.dataset.routed === 'yes' && source.dataset.published === 'yes' && target.dataset.published !== 'yes')
    return `Publish “${target.dataset.title}” first.`;
  return null;
}
function say(text, invalid = false) {
  if (!hint) return;
  hint.textContent = text;
  hint.classList.toggle('invalid', invalid);
  hint.hidden = !text;
}
function clearTargets() { document.querySelectorAll('.drop-target').forEach(r => r.classList.remove('drop-target')); }
document.addEventListener('dragstart', e => {
  const row = e.target.closest?.('.tree-row[draggable=true]');
  if (!row) return;
  dragged = row;
  closeMenus();
  row.classList.add('dragging');
  e.dataTransfer.effectAllowed = 'move';
  e.dataTransfer.setData('text/plain', row.dataset.title);
  say(`Drop “${row.dataset.title}” on the page it should move under.`);
});
document.addEventListener('dragend', () => {
  dragged?.classList.remove('dragging');
  dragged = null;
  clearTargets();
  say('');
});
document.addEventListener('dragover', e => {
  if (!dragged) return;
  const target = e.target.closest('.tree-row');
  clearTargets();
  if (!target) return;
  const problem = dropProblem(dragged, target);
  if (problem) { say(problem, true); return; }
  e.preventDefault();
  e.dataTransfer.dropEffect = 'move';
  target.classList.add('drop-target');
  say(`Move under “${target.dataset.title}”.`);
});
document.addEventListener('drop', e => {
  const source = dragged, target = e.target.closest('.tree-row');
  if (!source || !target || dropProblem(source, target)) return;
  e.preventDefault();
  const routed = source.dataset.routed === 'yes';
  const address = routed
    ? ` Its address becomes ${target.dataset.path.replace(/\/$/, '')}/${source.dataset.path.split('/').pop()} and the old address redirects.`
    : '';
  const unsaved = $('#state')?.textContent === 'Unsaved changes' ? '\n\nUnsaved changes will be lost.' : '';
  if (!confirm(`Move “${source.dataset.title}”${routed ? ' and its descendants' : ''} under “${target.dataset.title}”?${address}${unsaved}`))
    return;
  const form = document.createElement('form');
  form.method = 'post';
  form.action = `/admin/${source.dataset.id}?handler=Move`;
  const fields = {
    __RequestVerificationToken: $('input[name=__RequestVerificationToken]').value,
    version: source.dataset.version,
    moveParent: target.dataset.id
  };
  for (const [name, value] of Object.entries(fields)) {
    const input = document.createElement('input');
    input.type = 'hidden';
    input.name = name;
    input.value = value;
    form.append(input);
  }
  document.body.append(form);
  form.submit();
});
