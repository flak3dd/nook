import { readFile } from 'node:fs/promises';
import { spawn } from 'node:child_process';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const index = await readFile(resolve(root, 'index.html'), 'utf8');
const headers = await readFile(resolve(root, '_headers'), 'utf8');
for (const needle of ['rel="canonical"', 'property="og:image"', 'name="twitter:image"', '%%NOOK_SITE_ORIGIN%%']) {
  if (!index.includes(needle)) throw new Error(`index.html is missing ${needle}`);
}
for (const needle of ['Content-Security-Policy', 'Strict-Transport-Security', 'X-Content-Type-Options']) {
  if (!headers.includes(needle)) throw new Error(`_headers is missing ${needle}`);
}

await new Promise((resolvePromise, reject) => {
  const child = spawn(process.execPath, ['--check', 'script.js'], { cwd: root, stdio: 'inherit' });
  child.on('exit', (code) => code === 0 ? resolvePromise() : reject(new Error(`script.js check failed (${code})`)));
});
await new Promise((resolvePromise, reject) => {
  const child = spawn(process.execPath, ['scripts/build.mjs'], { cwd: root, stdio: 'inherit' });
  child.on('exit', (code) => code === 0 ? resolvePromise() : reject(new Error(`build failed (${code})`)));
});
const built = await readFile(resolve(root, 'dist/index.html'), 'utf8');
if (built.includes('%%NOOK_SITE_ORIGIN%%')) throw new Error('built index still contains the origin placeholder');
if (!built.includes('property="og:image"')) throw new Error('built index dropped og:image');
console.log('Website check passed.');
