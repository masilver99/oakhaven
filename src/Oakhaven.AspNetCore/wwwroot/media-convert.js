(() => {
    const form = document.getElementById('convert-form');
    if (!form) return;
    const status = document.getElementById('convert-status');
    const compare = document.getElementById('convert-compare');
    const create = document.getElementById('convert-create');
    const view = document.getElementById('convert-view');
    const result = document.getElementById('convert-image');
    const caption = document.getElementById('convert-caption');
    const quality = form.elements.quality;
    const output = document.getElementById('quality-value');
    const token = document.createElement('input');
    token.type = 'hidden';
    token.name = 'token';
    form.append(token);
    compare.hidden = false;
    let busy = false;

    // A comparison belongs to the settings it was made with.
    function changed() {
        quality.disabled = form.elements.mode.value !== 'photo';
        output.textContent = quality.value;
        token.value = '';
        view.hidden = true;
        status.textContent = '';
    }
    form.addEventListener('input', changed);
    changed();

    async function post(handler, data) {
        const response = await fetch('/admin/media?handler=' + handler, {
            method: 'POST', body: data, redirect: 'error', headers: { Accept: 'application/json' }
        });
        if (!response.ok) throw new Error();
        return response.json();
    }
    function lock(value, message) {
        busy = value;
        compare.disabled = create.disabled = value;
        if (message) status.textContent = message;
    }

    compare.onclick = async () => {
        if (busy) return;
        lock(true, 'Encoding at full size… large images can take several seconds.');
        try {
            const reply = await post('WebPCompare', new FormData(form));
            if (!reply.ok) { status.textContent = reply.message; return; }
            token.value = reply.token;
            status.textContent = 'WebP: ' + reply.message + (reply.larger
                ? '. This is larger than the original, so keep the original or try another setting.' : '.');
            caption.textContent = 'WebP · ' + reply.message;
            const original = view.querySelector('img[data-src]');
            if (!original.src) original.src = original.dataset.src;
            result.src = '/admin/media?handler=WebPPreview&token=' + encodeURIComponent(reply.token);
            view.hidden = false;
        } catch {
            status.textContent = 'Could not compare. Reload and try again.';
        } finally {
            lock(false);
        }
    };

    form.onsubmit = async event => {
        event.preventDefault();
        if (busy) return;
        lock(true, 'Creating the WebP draft…');
        try {
            const reply = await post('Convert', new FormData(form));
            status.textContent = reply.message + ' ';
            if (reply.saved) {
                const link = document.createElement('a');
                link.href = reply.url;
                link.textContent = 'Open the WebP draft';
                status.append(link);
            }
        } catch {
            status.textContent = 'Could not confirm the result. Check the library before retrying.';
        } finally {
            lock(false);
        }
    };

    // At 100% both panes scroll together, so the same pixels stay side by side.
    const panes = [...view.querySelectorAll('.pane')];
    document.getElementById('convert-actual').onchange = event =>
        view.querySelector('.compare').classList.toggle('actual', event.target.checked);
    let syncing = false;
    for (const pane of panes) pane.addEventListener('scroll', () => {
        if (syncing) return;
        syncing = true;
        for (const other of panes) if (other !== pane) { other.scrollLeft = pane.scrollLeft; other.scrollTop = pane.scrollTop; }
        requestAnimationFrame(() => { syncing = false; });
    });
})();
