import { cp, mkdir, readFile, rm, writeFile } from 'node:fs/promises';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const output = resolve(root, 'dist');
const origin = (process.env.NOOK_SITE_ORIGIN || '').trim().replace(/\/$/, '');
const publicFiles = [
  'index.html',
  '_headers',
  'styles.css',
  'dark-theme.css',
  'script.js',
  'theme.js',
  'manus-routes.json',
  'src/assets/nook-app-icon-green.svg',
  'src/assets/nook-icon-green.png',
  'src/assets/nook-hero-green.jpg',
  'src/assets/nook-hero-dark.jpg',
  'src/assets/fonts/manrope-latin-variable.woff2',
  'src/assets/fonts/ibm-plex-mono-latin-500.woff2',
  'src/assets/fonts/ibm-plex-mono-latin-600.woff2',
  'src/assets/fonts/OFL-Manrope.txt',
  'src/assets/fonts/OFL-IBMPlexMono.txt'
];

await rm(output, { recursive: true, force: true });
for (const path of publicFiles) {
  const target = resolve(output, path);
  await mkdir(dirname(target), { recursive: true });
  await cp(resolve(root, path), target);
  if (path === 'index.html') {
    const html = (await readFile(target, 'utf8')).replaceAll('%%NOOK_SITE_ORIGIN%%', origin);
    if (!origin && html.includes('%%NOOK_SITE_ORIGIN%%')) {
      throw new Error('Failed to rewrite the site origin placeholder.');
    }
    await writeFile(target, html);
  }
}
if (!origin) {
  console.log('Built without NOOK_SITE_ORIGIN. Canonical and og:image are root-relative until that variable is set.');
} else {
  console.log(`Built with site origin ${origin}`);
}
console.log(`Built ${publicFiles.length} public files in ${output}`);
