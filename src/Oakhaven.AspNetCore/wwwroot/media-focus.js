// Focus point editor. Click, tap or drag on the image, or use the arrow keys on the marker. The previews use the same
// geometry as FocusCrop in Oakhaven.Core, so they show what the site's templates deliver.
(() => {
    const panel = document.getElementById('focus');
    const form = document.getElementById('focus-form');
    const stage = panel?.querySelector('.focus-stage');
    const marker = document.getElementById('focus-marker');
    if (!panel || !form || !stage || !marker) return;
    const image = stage.querySelector('img');
    const width = Number(panel.dataset.width), height = Number(panel.dataset.height);
    const inputX = form.elements.focusX, inputY = form.elements.focusY;
    const saved = [inputX.value, inputY.value];
    const status = document.getElementById('focus-position');
    let dirty = false;

    // The largest rectangle of the ratio inside the image, centered on the point and clamped to the edges, expressed
    // as the object-position percentages that show it under object-fit: cover.
    function position(ratio, x, y) {
        let cropWidth = width, cropHeight = width / ratio;
        if (cropHeight > height) { cropWidth = height * ratio; cropHeight = height; }
        const clamp = (value, low, high) => Math.min(Math.max(value, low), high);
        const left = clamp(x * width - cropWidth / 2, 0, width - cropWidth);
        const top = clamp(y * height - cropHeight / 2, 0, height - cropHeight);
        const percent = (offset, spare) => spare < 0.5 ? 50 : clamp(offset / spare * 100, 0, 100);
        return [percent(left, width - cropWidth), percent(top, height - cropHeight)];
    }

    function show(x, y) {
        marker.style.left = (x * 100) + '%';
        marker.style.top = (y * 100) + '%';
        for (const preview of panel.querySelectorAll('.crop-previews img')) {
            const [px, py] = position(Number(preview.dataset.ratio), x, y);
            preview.style.objectPosition = `${px}% ${py}%`;
        }
    }

    function set(x, y) {
        x = Math.min(Math.max(x, 0), 1);
        y = Math.min(Math.max(y, 0), 1);
        inputX.value = (Math.round(x * 10000) / 100).toString();
        inputY.value = (Math.round(y * 10000) / 100).toString();
        dirty = inputX.value !== saved[0] || inputY.value !== saved[1];
        show(x, y);
    }

    const current = () => [Number(inputX.value) / 100, Number(inputY.value) / 100];
    const announce = () => { if (status) status.textContent = `Focus ${inputX.value}% across, ${inputY.value}% down`; };

    // Measured against the image itself, so any letterboxing around it is excluded.
    function fromPointer(event) {
        const box = image.getBoundingClientRect();
        if (box.width === 0 || box.height === 0) return;
        set((event.clientX - box.left) / box.width, (event.clientY - box.top) / box.height);
    }

    stage.addEventListener('pointerdown', event => {
        if (event.button !== 0) return;
        event.preventDefault();
        stage.setPointerCapture(event.pointerId);
        fromPointer(event);
        marker.focus({ preventScroll: true });
    });
    stage.addEventListener('pointermove', event => {
        if (stage.hasPointerCapture(event.pointerId)) fromPointer(event);
    });
    // Announced once when the pointer is released, not on every move.
    stage.addEventListener('pointerup', announce);

    marker.addEventListener('keydown', event => {
        const step = event.shiftKey ? 0.05 : 0.005;
        const moves = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] };
        const move = moves[event.key];
        if (!move) return;
        event.preventDefault();
        const [x, y] = current();
        set(x + move[0], y + move[1]);
        announce();
    });

    for (const input of [inputX, inputY])
        input.addEventListener('change', announce);
    for (const input of [inputX, inputY])
        input.addEventListener('input', () => {
            if (!input.checkValidity()) return;
            dirty = inputX.value !== saved[0] || inputY.value !== saved[1];
            show(...current());
        });

    form.addEventListener('submit', () => { dirty = false; });
    window.addEventListener('beforeunload', event => {
        if (dirty) { event.preventDefault(); event.returnValue = ''; }
    });

    marker.hidden = false;
    show(...current());
    if (location.hash === '#focus') panel.open = true;
})();
