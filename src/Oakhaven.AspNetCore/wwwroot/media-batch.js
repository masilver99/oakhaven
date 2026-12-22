(() => {
    const form = document.querySelector('#media-batch');
    if (!form) return;
    const get = id => document.getElementById(id);
    const make = (tag, text) => {
        const node = document.createElement(tag);
        node.textContent = text;
        return node;
    };
    const selectionKey = 'oak-media-selection';
    const selected = new Map();
    try {
        const stored = JSON.parse(sessionStorage.getItem(selectionKey));
        if (stored?.scope === form.dataset.scope && stored.user === form.dataset.user)
            for (const item of stored.items) selected.set(item.id, item);
    } catch { /* Selection works on this page without storage. */ }

    const boxes = [...document.querySelectorAll('.select-file')];
    const all = get('select-page');
    const dialog = get('batch-dialog');
    const fields = get('batch-fields');
    const apply = get('apply-batch');
    const close = get('batch-close');
    const status = get('batch-status');
    const list = get('batch-items');
    const convert = get('batch-convert');
    const created = get('batch-created');
    const itemOf = box => {
        const file = box.nextElementSibling.dataset;
        return { id: file.asset, version: file.version, name: box.dataset.name, alt: box.dataset.alt, access: box.dataset.access };
    };
    function sync() {
        for (const box of boxes) box.checked = selected.has(itemOf(box).id);
        const count = boxes.filter(box => box.checked).length;
        all.checked = count > 0 && count === boxes.length;
        all.indeterminate = count > 0 && count < boxes.length;
        all.disabled = boxes.length === 0;
        get('selection-count').textContent = selected.size + ' selected';
        for (const button of form.querySelectorAll('[data-operation], #deselect')) button.disabled = !selected.size;
        try {
            sessionStorage.setItem(selectionKey, JSON.stringify({
                user: form.dataset.user, scope: form.dataset.scope, items: [...selected.values()]
            }));
        } catch { /* Storage may be disabled. */ }
    }
    function select(box, checked) {
        const item = itemOf(box);
        if (checked) selected.set(item.id, item);
        else selected.delete(item.id);
    }
    for (const box of boxes) {
        // A file shown on this page carries its current version, which replaces any stored one.
        const current = itemOf(box);
        if (selected.has(current.id)) selected.set(current.id, current);
        box.hidden = false;
        box.onchange = () => { select(box, box.checked); sync(); };
    }
    all.onchange = () => { boxes.forEach(box => select(box, all.checked)); sync(); };
    get('deselect').onclick = () => { selected.clear(); sync(); };
    form.hidden = false;
    sync();

    let rows = [], action, refresh = false, busy = false;
    function lock(value) {
        busy = value;
        close.disabled = apply.disabled = value;
    }
    dialog.oncancel = event => { if (busy) event.preventDefault(); };
    close.onclick = () => dialog.close();
    dialog.onclose = () => {
        if (refresh) {
            const url = new URL(location.href);
            url.searchParams.delete('notice');
            url.searchParams.delete('selected');
            location.replace(url);
        }
    };
    function updateFields() {
        for (const mode of fields.querySelectorAll('[data-field]'))
            form.elements.namedItem(mode.dataset.field).disabled = mode.value !== 'set';
        for (const row of rows)
            row.alt.hidden = row.alt.disabled = form.elements.altMode.value !== 'individual';
    }
    fields.onchange = updateFields;
    // Two requests at a time, as uploads do. Each item still gets its own transaction and result.
    async function each(items, work) {
        let next = 0;
        const worker = async () => { while (next < items.length) await work(items[next++]); };
        await Promise.all([worker(), worker()]);
    }
    async function send(row, operation, shared) {
        // Each request gets its own copy, so concurrent rows never share IDs or per-file alt text.
        const data = new FormData();
        for (const [key, value] of shared) data.append(key, value);
        data.set('id', row.item.id);
        data.set('version', row.item.version);
        data.set('operation', operation);
        if (data.get('destination') === 'keep') data.delete('destination');
        if (action === 'edit' && form.elements.altMode.value === 'individual') {
            data.set('altMode', row.alt.value.trim() ? 'set' : 'clear');
            data.set('alt', row.alt.value);
        }
        row.result.textContent = 'Working…';
        try {
            // Conversion has its own handler, which answers JSON when asked.
            const target = operation === 'convert' ? '/admin/media?handler=Convert' : form.action;
            const response = await fetch(target, { method: 'POST', body: data, redirect: 'error', headers: { Accept: 'application/json' } });
            if (!response.ok) throw new Error();
            const result = await response.json();
            row.result.textContent = result.message;
            return result.saved;
        } catch {
            row.result.textContent = 'Could not confirm the result. Reload before retrying.';
            return false;
        }
    }
    async function open(operation, items = [...selected.values()]) {
        if (!items.length || busy) return;
        if (dirty && !confirm('Discard unsaved inspector changes before continuing?')) return;
        form.reset();
        sync();
        action = operation;
        fields.hidden = fields.disabled = operation !== 'edit';
        if (convert) convert.hidden = convert.disabled = operation !== 'convert';
        if (created) created.hidden = true;
        get('batch-heading').textContent = { edit: 'Edit selected files', review: 'Review removal', restore: 'Restore as drafts', convert: 'Convert to WebP' }[operation];
        list.replaceChildren();
        rows = items.map(item => {
            const li = make('li', item.name);
            if (operation === 'restore' && item.access) li.append(make('span', ' · Audience when republished: ' + item.access));
            const result = make('small', '');
            const alt = document.createElement('input');
            alt.maxLength = 250;
            alt.setAttribute('aria-label', 'Alt text for ' + item.name);
            alt.value = item.alt;
            li.append(result, alt);
            list.append(li);
            return { item, result, alt, eligible: true };
        });
        updateFields();
        apply.hidden = false;
        apply.textContent = operation === 'restore' ? 'Restore ' + rows.length + ' as drafts'
            : operation === 'convert' ? 'Convert ' + rows.length : 'Apply to ' + rows.length;
        status.textContent = rows.length + ' selected';
        dialog.showModal();
        if (operation === 'review') {
            lock(true);
            status.textContent = 'Checking current references…';
            await each(rows, async row => { row.eligible = await send(row, 'review', new FormData(form)); });
            const eligible = rows.filter(row => row.eligible).length;
            status.textContent = rows.length + ' selected · ' + eligible + ' can move · ' + (rows.length - eligible) + ' blocked';
            apply.textContent = 'Move ' + eligible + ' to Trash';
            apply.hidden = !eligible;
            action = 'trash';
            lock(false);
        }
    }
    for (const button of form.querySelectorAll('[data-operation]')) button.onclick = () => open(button.dataset.operation);
    // Restoring the inspected file leaves any batch selection alone.
    get('restore-one')?.addEventListener('click', event => {
        event.preventDefault();
        const item = event.currentTarget.dataset;
        open('restore', [{ id: item.id, version: item.version, name: item.name, alt: '', access: item.access }]);
    });
    form.onsubmit = async event => {
        event.preventDefault();
        if (busy || apply.hidden || !dialog.open) return;
        const data = new FormData(form);
        if (action === 'edit' && data.get('destination') === 'keep' && !data.get('addTags').trim() &&
            !data.get('removeTags').trim() && ['title','description','alt'].every(k => data.get(k + 'Mode') === 'keep')) {
            status.textContent = 'Choose at least one change.';
            return;
        }
        lock(true);
        fields.disabled = true;
        if (convert) convert.disabled = true;
        for (const row of rows) row.alt.disabled = true;
        let saved = 0;
        await each(rows.filter(row => row.eligible), async row => {
            if (await send(row, action, data)) {
                selected.delete(row.item.id);
                row.eligible = false;
                saved++;
            }
            sync();
        });
        const failed = rows.filter(row => row.eligible).length;
        status.textContent = saved + ' completed · ' + failed + ' failed · ' + selected.size + ' still selected';
        refresh = refresh || saved > 0;
        if (saved) dirty = false;
        // Failed rows keep their typed values, so a corrected edit can be retried without reopening.
        apply.hidden = !failed;
        apply.textContent = 'Retry ' + failed;
        fields.disabled = action !== 'edit';
        if (convert) convert.disabled = action !== 'convert';
        if (created && action === 'convert' && saved) created.hidden = false;
        updateFields();
        for (const row of rows) if (!row.eligible) row.alt.disabled = true;
        lock(false);
        (failed ? apply : close).focus();
    };
})();

(() => {
    const upload = document.querySelector('.upload');
    if (!upload) return;
    const input = upload.querySelector('[type=file]');
    const queue = document.getElementById('queue');
    const pending = [];
    let active = 0;
    input.multiple = true;
    window.addEventListener('beforeunload', event => {
        if (active) { event.preventDefault(); event.returnValue = true; }
    });
    function pump() {
        finish.disabled = true;
        while (active < 2 && pending.length) {
            const job = pending.shift();
            if (job.cancelled) continue;
            active++;
            const xhr = new XMLHttpRequest();
            job.button.onclick = () => xhr.abort();
            xhr.open('POST', '/admin/media?handler=Queue');
            xhr.responseType = 'json';
            job.result.textContent = 'Uploading…';
            xhr.upload.onprogress = event => {
                if (event.lengthComputable) job.result.textContent = Math.round(event.loaded / event.total * 100) + '%';
            };
            xhr.onabort = () => { job.cancelled = true; };
            xhr.onloadend = () => {
                active--;
                if (xhr.response?.saved) {
                    job.result.textContent = 'Uploaded as draft';
                    const link = document.createElement('a');
                    link.href = xhr.response.url;
                    link.textContent = 'Inspect';
                    job.button.replaceWith(link);
                } else {
                    job.result.textContent = job.cancelled ? 'Cancelled' : xhr.response?.message ??
                        (xhr.status === 413 ? 'File too large' : 'Upload unconfirmed. Check the library before retrying.');
                    job.button.textContent = 'Retry';
                    job.button.onclick = () => enqueue(job);
                }
                pump();
                finish.disabled = active > 0;
            };
            xhr.send(job.data);
        }
    }
    function enqueue(job) {
        job.cancelled = false;
        job.result.textContent = 'Waiting';
        job.button.textContent = 'Cancel';
        job.button.onclick = () => {
            job.cancelled = true;
            pending.splice(pending.indexOf(job), 1);
            job.result.textContent = 'Cancelled';
            job.button.textContent = 'Retry';
            job.button.onclick = () => enqueue(job);
        };
        pending.push(job);
        pump();
    }
    const finish = document.createElement('button');
    finish.type = 'button';
    finish.textContent = 'Refresh file list';
    finish.onclick = () => location.reload();
    function add(files, destination) {
        queue.after(finish);
        for (const file of files) {
            const data = new FormData();
            data.set('file', file);
            data.set('alt', files.length === 1 ? upload.elements.alt.value : '');
            data.set('destination', destination);
            data.set('__RequestVerificationToken', upload.elements.__RequestVerificationToken.value);
            const row = document.createElement('div');
            const result = document.createElement('small');
            const button = document.createElement('button');
            row.append(file.name, result, button);
            queue.append(row);
            enqueue({ data, result, button });
        }
        finish.disabled = active > 0;
        input.value = '';
        upload.elements.alt.disabled = false;
        input.closest('details').open = true;
    }
    upload.onsubmit = event => {
        if (input.files.length === 1 && !queue.children.length) return;
        event.preventDefault();
        add([...input.files], upload.elements.destination.value);
    };
    input.onchange = () => { upload.elements.alt.disabled = input.files.length > 1; };
    for (const target of document.querySelectorAll('#files, .folders [data-folder], .add-file')) {
        target.addEventListener('dragover', event => {
            if (event.dataTransfer.types.includes('Files')) event.preventDefault();
        });
        target.addEventListener('drop', event => {
            if (!event.dataTransfer.files.length) return;
            event.preventDefault();
            add([...event.dataTransfer.files], target.dataset.folder ?? upload.elements.destination.value);
        });
    }
})();
