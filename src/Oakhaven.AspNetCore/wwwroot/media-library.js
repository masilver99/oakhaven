const editor = document.querySelector('#edit-media');
let dirty = false;
editor?.addEventListener('input', () => { dirty = true; });
editor?.addEventListener('submit', () => { dirty = false; });
window.addEventListener('beforeunload', event => {
    if (dirty) {
        event.preventDefault();
        event.returnValue = true;
    }
});
// Keep normal GET links and form posts usable even when browser storage is disabled.
const locationKey = document.querySelector('.picker') ? 'picker-scroll' : 'media-scroll';
const narrow = matchMedia('(max-width:800px)');
function remember(row) {
    try {
        sessionStorage.setItem(locationKey, JSON.stringify({ top: window.scrollY, href: row?.href }));
    } catch { /* Storage unavailable. */ }
}
try {
    const returning = sessionStorage.getItem(locationKey);
    if (returning && !(narrow.matches && document.querySelector('.inspect'))) {
        sessionStorage.removeItem(locationKey);
        const { top, href } = JSON.parse(returning);
        window.scrollTo(0, top);
        const row = Array.from(document.querySelectorAll('.file')).find(link => link.href === href);
        row?.focus({ preventScroll: true });
    }
} catch { /* Ignore missing or invalid session data. */ }
document.querySelectorAll('.media:not(.picker) .file').forEach(row => row.addEventListener('click', () => remember(row)));
editor?.addEventListener('submit', () => {
    if (!narrow.matches) remember(document.querySelector('.file[aria-current=true]'));
});
document.querySelector('.find').addEventListener('formdata', event => {
    const data = event.formData;
    data.delete('__Invariant');
    for (const key of Array.from(data.keys())) {
        if (!data.get(key) || data.get(key) === 'false' && ['Filter.Ascending', 'Filter.MissingAlt', 'Filter.Recursive'].includes(key))
            data.delete(key);
    }
});
document.querySelector('#ViewMode').addEventListener('change', event => event.target.form.requestSubmit());


const filters = document.querySelector('.find');
const toggle = filters.querySelector('.filter-toggle');
filters.classList.add('compact');
toggle.addEventListener('click', () => {
    const compact = filters.classList.toggle('compact');
    toggle.setAttribute('aria-expanded', String(!compact));
});
const picker = document.querySelector('.picker');
const moveForm = document.querySelector('#move-file');
let dragged;
for (const file of document.querySelectorAll('.file')) {
    if (picker) {
        file.addEventListener('click', event => {
            event.preventDefault();
            parent.postMessage({ kind: 'oakhaven.image', id: file.dataset.asset, label: file.dataset.label }, location.origin);
        });
    } else if (moveForm) {
        file.addEventListener('dragstart', event => {
            dragged = file;
            event.dataTransfer.setData('text/plain', file.dataset.asset);
            event.dataTransfer.effectAllowed = 'move';
        });
        file.addEventListener('dragend', () => { dragged = null; });
    }
}
for (const folder of document.querySelectorAll('[data-folder]')) {
    folder.addEventListener('dragover', event => {
        if (!dragged) return;
        event.preventDefault();
        folder.classList.add('target');
    });
    folder.addEventListener('dragleave', () => folder.classList.remove('target'));
    folder.addEventListener('drop', event => {
        event.preventDefault();
        folder.classList.remove('target');
        if (!dragged || !moveForm) return;
        moveForm.elements.namedItem('id').value = dragged.dataset.asset;
        moveForm.elements.namedItem('version').value = dragged.dataset.version;
        moveForm.elements.namedItem('destination').value = folder.dataset.folder;
        moveForm.requestSubmit();
    });
}

// Suggest the next tag while retaining names already entered.
const matchMode = document.querySelector('#Filter_TagMode');
function syncMatchMode() {
    document.querySelector('#Filter_Tags').disabled = matchMode.value === 'Untagged';
}
matchMode.addEventListener('change', syncMatchMode);
syncMatchMode();
const suggestions = document.querySelector('#tag-names');
const names = Array.from(suggestions.options, option => option.value);
for (const field of document.querySelectorAll('[list=tag-names]')) {
    function suggest() {
        const prefix = field.value.slice(0, field.value.lastIndexOf(',') + 1);
        const used = prefix.split(',').map(tag => tag.trim().toUpperCase());
        suggestions.replaceChildren(...names.filter(tag => !used.includes(tag.toUpperCase()))
            .map(tag => new Option('', prefix ? prefix + ' ' + tag : tag)));
    }
    field.addEventListener('focus', suggest);
    field.addEventListener('input', suggest);
}


// After clearing a copy the page returns to #copies, so show the panel that was being used.
if (location.hash === '#copies') document.getElementById('copies')?.setAttribute('open', '');

// Admin search's "Upload files" opens the upload form.
function revealUpload() {
    const upload = document.querySelector('.add-file');
    if (location.hash !== '#upload' || !upload) return;
    upload.open = true;
    upload.scrollIntoView({block: 'nearest'});
    upload.querySelector('input[type=file]')?.focus();
    history.replaceState(null, '', location.pathname + location.search);
}
revealUpload();
window.addEventListener('hashchange', revealUpload);
