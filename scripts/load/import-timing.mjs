#!/usr/bin/env node
// W6-C01 (W6 review; GAP-W6-005, GAP-W5-002, GAP-W5.1-002): measures the catalog import at controlled batch sizes on a
// LOCAL, ISOLATED copy of the demo database (synthetic data only), and what other screens feel while it runs.
//   - For each batch size in P23_SIZES (default 100,250,500,1000) it imports that many NEW synthetic items (codes
//     SYNT-<run>-<n>, each with a small stock quantity so the stock ledger and place paths run too) through the normal
//     preview + import APIs (same checks, bulk lock, operation key).
//   - Before and during each import it times a set of everyday reads in a loop (item search, barcode lookup, stock at
//     the main place, dashboard): "idle" vs "during import", p50 / p95 / max and errors.
//   - Billing during the import: run counter-load.mjs in a second window at the same time (see Performance_W6-3.md).
//   - Results go to scripts/load/import-timing-results-<time>.json (no password, no token). Targets are NOT applied.
// Use a restored copy (Performance_W6-3.md section 0), with the SQL console log turned off. Never customer data.
//
// PowerShell (sign in as the OWNER; type the app password when asked):
//   $env:P23_API = "http://localhost:5210/api"; $env:P23_STORE = "c4-walkthrough"; $env:P23_EMAIL = "owner@c4walkthrough.test"
//   $sec = Read-Host "Password" -AsSecureString; $env:P23_PASSWORD = [System.Net.NetworkCredential]::new('', $sec).Password; Remove-Variable sec
//   node scripts/load/import-timing.mjs
//   Remove-Item Env:P23_PASSWORD
import { randomUUID } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import { cpus, totalmem, platform, release } from 'node:os';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { apiBase, client, env, required, stats } from './lib.mjs';

const api = apiBase();
const need = required(['P23_STORE', 'P23_EMAIL', 'P23_PASSWORD']);
const SIZES = env('P23_SIZES', '100,250,500,1000').split(',').map((s) => Number(s.trim())).filter((n) => n > 0 && n <= 5000);
const IDLE_MS = Math.max(1000, Number(env('P23_IDLE_MS', '5000')));
const run = new Date().toISOString().replace(/[-:T.Z]/g, '').slice(4, 12);   // MMDDhhmm
const { call, signIn } = client(api, need.P23_STORE);

const kinds = ['Emulsion', 'Enamel', 'Primer', 'Putty', 'Brush'];
const itemRow = (size, i) => {
  const n = String(i).padStart(5, '0');
  const kind = kinds[i % kinds.length];
  return {
    rowNumber: i, productCode: `SYNT-${run}-${size}-${n}`, productName: `Synthetic timing ${kind} ${n}`, categoryName: `Synthetic ${kind}`,
    brandName: 'Synthetic Asian', hsnCode: '3209', gstRate: 18, taxInclusive: true, sku: `SYNT-${run}-${size}-${n}`, size: '1L',
    costPrice: 50, sellingPrice: 65, mrp: 70, stockQuantity: 5,
  };
};

async function ensureNamed(path, names) {
  const list = await call('GET', path);
  const have = new Set((Array.isArray(list.data) ? list.data : list.data?.items ?? []).map((x) => String(x.name).toLowerCase()));
  for (const name of names) if (!have.has(name.toLowerCase())) await call('POST', path, { name });
}

async function probes() {
  const places = await call('GET', '/stock-places');
  const main = (Array.isArray(places.data) ? places.data : []).find((p) => p.isDefault) ?? (Array.isArray(places.data) ? places.data[0] : null);
  const list = {
    itemSearch: () => call('GET', `/product-search?searchTerm=${encodeURIComponent('Synthetic')}`),
    scanLookup: () => call('GET', `/product-search?searchTerm=${encodeURIComponent('SYNV-00001')}&exact=true`),
    dashboard: () => call('GET', '/dashboard/summary'),
  };
  if (main) list.stockAtMainPlace = () => call('GET', `/stock-places/${main.kind}/${main.locationId}/stock?page=1&pageSize=50`);
  return list;
}

// Runs every probe in turn until stop() is called; returns timings per probe.
function loop(list) {
  const times = Object.fromEntries(Object.keys(list).map((k) => [k, []]));
  const errors = Object.fromEntries(Object.keys(list).map((k) => [k, 0]));
  let running = true;
  const done = (async () => {
    while (running) {
      for (const [name, fn] of Object.entries(list)) {
        if (!running) break;
        const t = performance.now();
        try {
          const r = await fn();
          if (r.status >= 400) errors[name]++;
          else times[name].push(performance.now() - t);
        } catch { errors[name]++; }
      }
    }
  })();
  return async () => {
    running = false;
    await done;
    return Object.fromEntries(Object.keys(list).map((k) => [k, { ...stats(times[k]), errors: errors[k] }]));
  };
}

async function main() {
  await signIn(need.P23_EMAIL, need.P23_PASSWORD);
  await ensureNamed('/Categories', kinds.map((k) => `Synthetic ${k}`));
  await ensureNamed('/Brands', ['Synthetic Asian']);
  const list = await probes();
  const started = new Date();
  const results = [];
  for (const size of SIZES) {
    const rows = Array.from({ length: size }, (_, k) => itemRow(size, k + 1));
    const stopIdle = loop(list);
    await new Promise((r) => setTimeout(r, IDLE_MS));
    const idle = await stopIdle();

    const stopBusy = loop(list);
    const t0 = performance.now();
    const p = await call('POST', '/catalog/import/preview', { rows });
    const previewMs = Math.round(performance.now() - t0);
    let commitMs = null, imported = null, status = p.status, error = null;
    if (p.status === 200) {
      const t1 = performance.now();
      const c = await call('POST', '/catalog/import/commit', { previewBatchId: p.data.previewBatchId, batchHash: p.data.batchHash, rows },
        { 'Idempotency-Key': `import-timing-${run}-${size}-${randomUUID()}` });
      commitMs = Math.round(performance.now() - t1);
      status = c.status;
      imported = c.data?.importedRows ?? null;
      if (c.status !== 200) error = JSON.stringify(c.data).slice(0, 300);
    } else error = JSON.stringify(p.data).slice(0, 300);
    const during = await stopBusy();
    const row = { batchSize: size, previewMs, commitMs, imported, rowsPerSecond: commitMs ? Math.round((size / commitMs) * 1000 * 10) / 10 : null, status, error, idle, during };
    results.push(row);
    console.log(`Batch ${size}: preview ${previewMs} ms, import ${commitMs ?? '-'} ms (${row.rowsPerSecond ?? '-'} rows/s), HTTP ${status}${error ? ' ' + error : ''}`);
    for (const k of Object.keys(during))
      console.log(`  ${k.padEnd(18)} idle p50/p95 ${idle[k].p50Ms}/${idle[k].p95Ms} ms   during import p50/p95/max ${during[k].p50Ms}/${during[k].p95Ms}/${during[k].maxMs} ms, errors ${during[k].errors}`);
  }
  const out = {
    script: 'import-timing.mjs (W6-C01)', startedAt: started.toISOString(), finishedAt: new Date().toISOString(), runId: run,
    machine: { platform: `${platform()} ${release()}`, cpus: cpus().length, cpuModel: cpus()[0]?.model, memoryGb: Math.round(totalmem() / 1e9) },
    note: 'Synthetic data on a local isolated copy. Proposed targets are not approved; none is applied here.',
    results,
  };
  const file = join(dirname(fileURLToPath(import.meta.url)), `import-timing-results-${started.toISOString().replace(/[:.]/g, '-')}.json`);
  writeFileSync(file, JSON.stringify(out, null, 2));
  console.log(`Saved ${file}`);
}

main().catch((e) => { console.error(e?.message ?? e); process.exit(1); });
