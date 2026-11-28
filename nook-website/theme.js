(() => {
  'use strict';

  const toggle = document.querySelector('#theme-toggle');
  const label = document.querySelector('#theme-toggle-label');
  const themeColor = document.querySelector('meta[name="theme-color"]');
  if (!(toggle instanceof HTMLButtonElement) || !label) return;

  // The concept opens in dark mode. Switching is local to the current page view.
  toggle.hidden = false;
  toggle.addEventListener('click', () => {
    const dark = document.documentElement.dataset.theme !== 'dark';
    document.documentElement.dataset.theme = dark ? 'dark' : 'light';
    label.textContent = dark ? 'Light' : 'Dark';
    toggle.setAttribute('aria-label', dark ? 'Switch to light theme' : 'Switch to dark theme');
    if (themeColor) themeColor.setAttribute('content', dark ? '#101915' : '#f8faf6');
  });
})();
