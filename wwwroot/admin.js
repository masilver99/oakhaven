const $ = s => document.querySelector(s);
const editor = $('#editor'), frame = $('iframe');
let timer, request;
function selectTab(tab) {
  document.querySelectorAll('[data-tab]').forEach(b => b.classList.toggle('active',b.dataset.tab===tab));
  document.querySelectorAll('[data-panel]').forEach(p => p.hidden=p.dataset.panel!==tab);
  $('.work').classList.toggle('wide',tab==='Preview');
  sessionStorage.setItem(location.pathname,tab);
}
document.querySelectorAll('[data-tab]').forEach(b=>b.onclick=()=>selectTab(b.dataset.tab));
selectTab($('[role=alert]')?'Properties':sessionStorage.getItem(location.pathname)||'Properties');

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
    if(!response.ok) throw Error();
    frame.srcdoc=await response.text();
  } catch(error) {
    if(error.name!=='AbortError') frame.srcdoc='<p>Preview unavailable. Reload the editor.</p>';
  }
}
function changed() {
  $('#state').textContent='Unsaved changes';
  clearTimeout(timer);
  timer=setTimeout(()=>preview(),220);
}
$('#draft').onclick=()=>preview();
if($('#live')) $('#live').onclick=()=>preview(true);
editor.oninput=e=>{if(e.target.id!=='filter')changed()};
if($('#filter')) $('#filter').oninput=e=>{
  const query=e.target.value.trim().toLowerCase();
  for(const group of document.querySelectorAll('.group')){
    const labels=[...group.querySelectorAll('label')];
    labels.forEach(l=>l.hidden=!l.dataset.label.toLowerCase().includes(query));
    group.hidden=labels.every(l=>l.hidden);
    if(query)group.open=true;
  }
};
$('#add').onclick=()=>{
  $('#blocks').append($('#new').content.cloneNode(true));
  $('#blocks').lastElementChild.querySelector('input').focus();
  changed();
};
$('#blocks').onclick=e=>{
  const action=e.target.dataset.move, block=e.target.closest('fieldset');
  if(!action)return;
  if(action==='remove')block.remove();
  if(action==='up'&&block.previousElementSibling)block.previousElementSibling.before(block);
  if(action==='down'&&block.nextElementSibling)block.nextElementSibling.after(block);
  changed();
};
editor.onkeydown=e=>{if(e.key==='Enter'&&e.target.tagName==='INPUT')e.preventDefault()};
setTimeout(()=>$('output')?.remove(),3000);
preview();
