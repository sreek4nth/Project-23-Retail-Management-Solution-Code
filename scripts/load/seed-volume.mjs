#!/usr/bin/env node
// W6-3 (W6-03; NR-25): builds a representative data volume on a LOCAL demo system with SYNTHETIC data only, through
// the normal owner import APIs (same checks, preview then import, replay-safe). Never point it at customer data.
//   - P23_ITEMS synthetic items (default 3000) with a stock quantity, via the catalog import, in batches of P23_BATCH rows (default 250);
//   - P23_CUSTOMERS synthetic customers (default 2000), via the opening data import.
// Bills are added with counter-load.mjs (P23_BILLS x P23_COUNTERS; use P23_CODE=SYNV-00001, which has 1000 in stock). Running this again adds nothing: every row is
// "already imported". Item codes start with SYNV- and customer mobiles with 70000, so they are easy to tell apart.
//
// PowerShell (sign in as the OWNER; type the password when asked):
//   $env:P23_API = "http://localhost:5210/api"; $env:P23_STORE = "c4-walkthrough"; $env:P23_EMAIL = "owner@c4walkthrough.test"
//   $sec = Read-Host "Password" -AsSecureString; $env:P23_PASSWORD = [System.Net.NetworkCredential]::new('', $sec).Password; Remove-Variable sec
//   node scripts/load/seed-volume.mjs
//   Remove-Item Env:P23_PASSWORD
import { randomUUID } from 'node:crypto';
import { apiBase, client, env, required } from './lib.mjs';

const api = apiBase();
const need = required(['P23_STORE', 'P23_EMAIL', 'P23_PASSWORD']);
const ITEMS = Math.max(1, Number(env('P23_ITEMS', '3000')));
// W6-5: smaller batches keep each request well under the client's 5-minute response limit and show progress.
const BATCH = Math.max(1, Math.min(5000, Number(process.env.P23_BATCH || 250)));
const CUSTOMERS = Math.max(0, Number(env('P23_CUSTOMERS', '2000')));
const { call, signIn } = client(api, need.P23_STORE);
const brands = ['Synthetic Asian', 'Synthetic Berger', 'Synthetic Nerolac', 'Synthetic Dulux', 'Synthetic Indigo'];
const kinds = ['Emulsion', 'Enamel', 'Primer', 'Putty', 'Distemper', 'Brush', 'Roller', 'Thinner', 'Tape', 'Sandpaper'];

function itemRow(i) {
  const n = String(i).padStart(5, '0');
  const kind = kinds[i % kinds.length];
  const cost = 40 + (i % 50) * 7;
  return {
    rowNumber: i, productCode: `SYNV-${n}`, productName: `Synthetic ${kind} ${n}`, categoryName: `Synthetic ${kind}`,
    brandName: brands[i % brands.length], hsnCode: kind === 'Brush' || kind === 'Roller' ? '9603' : '3209', gstRate: 18,
    taxInclusive: true, sku: `SYNV-${n}`, size: ['1L', '4L', '10L', '20L'][i % 4], costPrice: cost,
    sellingPrice: Math.round(cost * 1.3), mrp: Math.round(cost * 1.45),
    stockQuantity: i <= 10 ? 1000 : 50 + (i % 20) * 10,   // SYNV-00001..10 carry enough stock for counter-load.mjs
  };
}

// Categories and brands must exist before the catalog import uses them by name.
async function ensureNamed(path, names) {
  const list = await call('GET', path);
  const have = new Set((Array.isArray(list.data) ? list.data : list.data?.items ?? []).map((x) => String(x.name).toLowerCase()));
  for (const name of names) {
    if (have.has(name.toLowerCase())) continue;
    const r = await call('POST', path, { name });
    if (r.status >= 300) { console.error(`Could not add ${name} (${path}, HTTP ${r.status}).`); process.exit(1); }
  }
}

async function catalog() {
  await ensureNamed('/Categories', kinds.map((k) => `Synthetic ${k}`));
  await ensureNamed('/Brands', brands);
  for (let start = 1; start <= ITEMS; start += BATCH) {
    const rows = [];
    for (let i = start; i < Math.min(start + BATCH, ITEMS + 1); i++) rows.push(itemRow(i));
    const t = performance.now();
    console.log(`Items ${start}-${start + rows.length - 1}: checking...`);
    const p = await call('POST', '/catalog/import/preview', { rows });
    if (p.status !== 200) { console.error(`Catalog preview failed (HTTP ${p.status}): ${JSON.stringify(p.data).slice(0, 300)}`); process.exit(1); }
    const previewMs = Math.round(performance.now() - t);
    if (p.data.validRows === 0) { console.log(`Items ${start}-${start + rows.length - 1}: already there (${p.data.alreadyImportedRows}), preview ${previewMs} ms.`); continue; }
    const t2 = performance.now();
    const c = await call('POST', '/catalog/import/commit', { previewBatchId: p.data.previewBatchId, batchHash: p.data.batchHash, rows }, { 'Idempotency-Key': `seed-items-${start}-${randomUUID()}` });
    if (c.status !== 200) { console.error(`Catalog import failed (HTTP ${c.status}): ${JSON.stringify(c.data).slice(0, 300)}`); process.exit(1); }
    console.log(`Items ${start}-${start + rows.length - 1}: ${c.data.importedRows} imported, ${c.data.alreadyImportedRows} already there; preview ${previewMs} ms, import ${Math.round(performance.now() - t2)} ms.`);
  }
}

async function customers() {
  if (CUSTOMERS === 0) return;
  for (let start = 1; start <= CUSTOMERS; start += BATCH) {
    const rows = [];
    for (let i = start; i < Math.min(start + BATCH, CUSTOMERS + 1); i++)
      rows.push({ rowNumber: i, name: `Synthetic Customer ${String(i).padStart(5, '0')}`, mobile: `70000${String(i).padStart(5, '0')}` });
    const t = performance.now();
    console.log(`Customers ${start}-${start + rows.length - 1}: checking...`);
    const p = await call('POST', '/opening-import/preview', { kind: 'Customers', rows });
    if (p.status !== 200) { console.error(`Customer preview failed (HTTP ${p.status}): ${JSON.stringify(p.data).slice(0, 300)}`); process.exit(1); }
    const previewMs = Math.round(performance.now() - t);
    if (p.data.newRows === 0) { console.log(`Customers ${start}-${start + rows.length - 1}: already there, preview ${previewMs} ms.`); continue; }
    const t2 = performance.now();
    const c = await call('POST', '/opening-import/commit', { kind: 'Customers', batchHash: p.data.batchHash, fileName: 'seed-volume', rows }, { 'Idempotency-Key': `seed-cust-${start}-${randomUUID()}` });
    if (c.status !== 200) { console.error(`Customer import failed (HTTP ${c.status}): ${JSON.stringify(c.data).slice(0, 300)}`); process.exit(1); }
    console.log(`Customers ${start}-${start + rows.length - 1}: ${c.data.importedRows} imported; preview ${previewMs} ms, import ${Math.round(performance.now() - t2)} ms.`);
  }
}

await signIn(need.P23_EMAIL, need.P23_PASSWORD);
await catalog();
await customers();
console.log('Done. Add bills with counter-load.mjs, then time the reads with read-load.mjs.');
