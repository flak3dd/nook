(() => {
  'use strict';

  // These examples are deliberately fictional. Nothing is submitted, stored or copied.
  /** @type {Record<string, {category: string, title: string, description: string, terms: string}>} */
  const examples = {
    email: { category: 'secrets', title: 'Email login', description: 'An example password, shown here only as a placeholder: ••••••••••••', terms: 'email login password secrets credential account' },
    recovery: { category: 'secrets', title: 'Recovery codes', description: 'A fictional place to keep backup codes for an account.', terms: 'recovery codes backup secret account' },
    note: { category: 'notes', title: 'Account notes', description: 'A fictional reminder that sits alongside your important details.', terms: 'account notes reminder instructions' }
  };

  const search = document.querySelector('#demo-search');
  const categories = Array.from(document.querySelectorAll('button')).filter((button) => button.matches('.category'));
  const items = Array.from(document.querySelectorAll('button')).filter((button) => button.matches('.demo-item'));
  const empty = document.querySelector('#demo-empty');
  const detail = document.querySelector('#demo-detail');
  const title = document.querySelector('#detail-title');
  const body = document.querySelector('#detail-body');
  if (!(search instanceof HTMLInputElement) || !empty || !detail || !title || !body) return;

  let currentCategory = 'all';
  let selected = 'email';

  function render() {
    if (!(search instanceof HTMLInputElement) || !(empty instanceof HTMLElement) || !(detail instanceof HTMLElement) || !title || !body) return;
    const query = search.value.trim().toLocaleLowerCase();
    const visible = items.filter((item) => {
      const example = examples[item.dataset.item || ''];
      const matches = !!example && (currentCategory === 'all' || example.category === currentCategory)
        && query.split(/\s+/).every((term) => example.terms.includes(term));
      item.hidden = !matches;
      return matches;
    });

    if (!visible.some((item) => item.dataset.item === selected)) {
      selected = visible[0]?.dataset.item || '';
    }
    items.forEach((item) => {
      const isSelected = item.dataset.item === selected;
      item.classList.toggle('selected', isSelected);
      item.setAttribute('aria-pressed', String(isSelected));
    });
    categories.forEach((button) => {
      const isActive = button.dataset.category === currentCategory;
      button.classList.toggle('active', isActive);
      button.setAttribute('aria-pressed', String(isActive));
    });
    empty.hidden = visible.length > 0;
    detail.hidden = !selected;
    if (selected) {
      title.textContent = examples[selected].title;
      body.textContent = examples[selected].description;
    }
  }

  search.addEventListener('input', render);
  categories.forEach((button) => button.addEventListener('click', () => {
    currentCategory = button.dataset.category || 'all';
    render();
  }));
  items.forEach((item) => item.addEventListener('click', () => {
    selected = item.dataset.item || '';
    render();
  }));
})();
