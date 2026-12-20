// Destructive buttons ask first. Shared by admin pages without the editor script.
document.addEventListener('click', e => {
  const button = e.target.closest('[data-confirm]');
  if (button && !confirm(button.dataset.confirm)) e.preventDefault();
});
