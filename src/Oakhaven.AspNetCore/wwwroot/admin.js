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
