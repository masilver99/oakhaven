for (const row of document.querySelectorAll('.setting')) {
  const toggle = row.querySelector('input[type=checkbox]');
  const box = row.querySelector('fieldset');
  const input = box.querySelector('input[type=hidden]');
  let custom = input.value;
  function refresh() {
    if (!toggle.checked) custom = input.value;
    box.disabled = !toggle.checked;
    input.value = toggle.checked ? custom : box.dataset.default;
    box.replaceChildren(input);
    renderField(box, JSON.parse(box.dataset.structured), input.value, value => input.value = value);
  }
  toggle.onchange = refresh;
  refresh();
}
// Fields are drawn after the browser first scrolls to the address's fragment, so scroll again.
if (location.hash) document.getElementById(decodeURIComponent(location.hash.slice(1)))?.scrollIntoView({block: 'center'});
document.querySelector('#editor .primary').disabled = false;
document.querySelector('#editor').addEventListener('submit', event => {
  if (event.submitter?.value === 'reset' && !confirm('Reset this group to deployment defaults?'))
    event.preventDefault();
});
