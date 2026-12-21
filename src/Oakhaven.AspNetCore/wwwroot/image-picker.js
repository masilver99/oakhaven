(() => {
    const dialog = document.querySelector('#image-picker');
    let frame;
    let field;
    for (const button of document.querySelectorAll('.choose-image')) {
        button.addEventListener('click', event => {
            event.preventDefault();
            field = button.previousElementSibling;
            frame = document.createElement('iframe');
            frame.title = 'Search media';
            frame.src = '/admin/media?Pick=true&ViewMode=Grid';
            dialog.append(frame);
            dialog.showModal();
        });
    }
    dialog.querySelector('button').onclick = () => dialog.close();
    dialog.addEventListener('close', () => { frame.remove(); field = null; });
    window.addEventListener('message', event => {
        if (!field || !dialog.open || event.origin !== location.origin || event.source !== frame.contentWindow ||
            event.data?.kind !== 'oakhaven.image') return;
        const { id, label } = event.data;
        field.options.length = 1;
        field.add(new Option(label, id, true, true));
        field.dispatchEvent(new Event('input', { bubbles: true }));
        dialog.close();
    });
})();
