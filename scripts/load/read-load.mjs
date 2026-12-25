#!/usr/bin/env node
// W6-3 (W6-03; NR-25): times the heavy READ paths of a LOCAL demo system at a representative data volume (see
// seed-volume.mjs and counter-load.mjs), with SYNTHETIC data only. Never point it at customer data.
//   - Each measure is called P23_REPEAT times (default 10) by P23_USERS parallel users (default 3, same sign-in).
//   - Prints count, errors, p50, p95 and slowest per measure, and writes them to a JSON file in this folder with the
//     machine (CPU, memory) and the run settings. No password, token or customer data is written.
//   - No target is applied here: none is approved (GAP-W5-002, DEC-10). Proposed targets are written separately and
//     marked "proposed" (docs/w6/Performance_W6-3.md).
// Sign in as the OWNER (several measures are owner reports). A shop must exist; the main place is used for stock.
//
// PowerShell:
//   $env:P23_API = "http://localhost:5210/api"; $env:P23_STORE = "c4-walkthrough"; $env:P23_EMAIL = "owner@c4walkthrough.test"
//   $env:P23_PASSWORD = Read-Host "Password"
//   node scripts/load/read-load.mjs
//   Remove-Item Env:P23_PASSWORD
// Optional: P23_ITEMS / P23_CUSTOMERS (the seeded volume, for scan codes and the import preview), P23_USERS, P23_REPEAT.
import { writeFileSync } from 'node:fs';
import os from 'node:os';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { apiBase, client, env, iso, required, stats } from './lib.mjs';

const api = apiBase();
const need = required(['P23_STORE', 'P23_EMAIL', 'P23_PASSWORD']);
const USERS = Math.max(1, Number(env('P23_USERS', '3')));
const REPEAT = Math.max(1, Number(env('P23_REPEAT', '10')));
const ITEMS = Math.max(1, Number(env('P23_ITEMS', '3000')));
const CUSTOMERS = Math.max(0, Number(env('P23_CUSTOMERS', '2000')));
const { call, signIn } = client(api, need.P23_STORE);

const today = new Date();
const monthStart = new Date(today.getFullYear(), today.getMonth(), 1);
const range = `from=${iso(monthStart)}&to=${iso(today)}`;
const legacyRange = `fromDate=${iso(monthStart)}&toDate=${iso(today)}`;
const randomSku = () => `SYNV-${String(1 + Math.floor(Math.random() * ITEMS)).padStart(5, '0')}`;

async function main() {
  await signIn(need.P23_EMAIL, need.P23_PASSWORD);
  const places = await call('GET', '/stock-places');
  const main = Array.isArray(places.data) ? (places.data.find((p) => p.isDefault) ?? places.data[0]) : null;
  if (!main) { console.error('No stock place found. Set up a shop first.'); process.exit(1); }

  const previewRows = [];
  for (let i = 1; i <= CUSTOMERS; i++) previewRows.push({ rowNumber: i, name: `Synthetic Customer ${String(i).padStart(5, '0')}`, mobile: `70000${String(i).padStart(5, '0')}` });

  const measures = {
    itemSearch: () => call('GET', `/product-search?searchTerm=${encodeURIComponent('Synthetic Emulsion')}`),
    scanLookup: () => call('GET', `/product-search?searchTerm=${randomSku()}&exact=true`),
    customerSearch: () => call('GET', `/customers?searchTerm=70000`),
    dashboard: () => call('GET', '/dashboard/summary'),
    businessSummaryMonth: () => call('GET', `/business-reports/summary?scope=Group&${range}`),
    businessItemsMonth: () => call('GET', `/business-reports/items?scope=Group&${range}`),
    businessDocumentsMonth: () => call('GET', `/business-reports/documents?scope=Group&${range}`),
    stockAtMainPlace: () => call('GET', `/stock-places/${main.kind}/${main.locationId}/stock?page=1&pageSize=50`),
    salesReportMonth: () => call('GET', `/reports/sales?${legacyRange}`),
    inventoryValuation: () => call('GET', '/reports/inventory-valuation'),
    customerBalances: () => call('GET', '/reports/customer-balances'),
    catalogExportCsv: () => call('GET', '/catalog/export/master'),
    dayBookToday: () => call('GET', `/daybook?shopId=${main.shopId}&date=${iso(today)}`),
    operationsList: () => call('GET', '/operations'),
    ...(CUSTOMERS > 0 ? { openingImportPreview: () => call('POST', '/opening-import/preview', { kind: 'Customers', rows: previewRows }) } : {}),
  };

  const results = {};
  const started = new Date();
  for (const [name, fn] of Object.entries(measures)) {
    const samples = []; const errors = []; let bytes = 0;
    const user = async () => {
      for (let i = 0; i < REPEAT; i++) {
        const t = performance.now();
        try {
          const r = await fn();
          const ms = performance.now() - t;
          if (r.status >= 200 && r.status < 300) { samples.push(ms); bytes = Math.max(bytes, r.bytes); }
          else errors.push(`HTTP ${r.status}`);
        } catch (e) { errors.push(String(e?.message ?? e)); }
      }
    };
    await Promise.all(Array.from({ length: USERS }, user));
    results[name] = { ...stats(samples), errors: errors.length, firstError: errors[0] ?? null, largestAnswerBytes: bytes };
    const s = results[name];
    console.log(`${name.padEnd(24)} n=${String(s.count).padStart(3)} err=${String(s.errors).padStart(2)}  p50=${String(s.p50Ms ?? '-').padStart(6)} ms  p95=${String(s.p95Ms ?? '-').padStart(6)} ms  max=${String(s.maxMs ?? '-').padStart(6)} ms`);
  }

  const out = {
    kind: 'W6-3 read load (synthetic, local)', startedAt: started.toISOString(), finishedAt: new Date().toISOString(),
    settings: { users: USERS, repeat: REPEAT, seededItems: ITEMS, seededCustomers: CUSTOMERS, api },
    machine: { platform: `${os.platform()} ${os.release()}`, cpus: os.cpus().length, cpuModel: os.cpus()[0]?.model ?? null, memoryGb: Math.round(os.totalmem() / 1024 ** 3), node: process.version },
    targetsApplied: 'none (no approved targets; GAP-W5-002, DEC-10)',
    results,
  };
  const file = join(dirname(fileURLToPath(import.meta.url)), `read-load-results-${started.toISOString().replace(/[:.]/g, '-')}.json`);
  writeFileSync(file, JSON.stringify(out, null, 2));
  console.log(`Results written to ${file}`);
}

main().catch((e) => { console.error(e?.message ?? e); process.exit(1); });
