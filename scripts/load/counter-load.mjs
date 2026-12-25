#!/usr/bin/env node
// W5.1-3 (W5.1-03; NR-09, NR-25; POS-18; Set 02 09 "measured lookup, scan-to-cart and billing performance").
// Representative counter load against a LOCAL demo system with SYNTHETIC data only. Never point it at customer data.
//
// What it does (all through the normal API, with the normal checks):
//   1. Signs in once (the password is read from an environment variable and never printed or written).
//   2. Runs N counters at the same time. Each counter repeats: item lookup (search), scan lookup (exact code),
//      and posting a one-line UPI bill with its own operation ID.
//   3. Exactly-once checks: the same bill sent again with the same ID returns the same bill; two requests with one
//      ID sent at the same time make one bill; a request abandoned by the client (lost answer) and sent again with
//      the same ID makes one bill.
//   4. Prints count, errors, p50, p95 and slowest per measure, and writes the same to a JSON file in this folder
//      (no password, no token, no customer data). No target is applied: none is approved (GAP-W5-002, DEC-10).
//
// Before running: start the backend; sign in on screen as the same user and open a shift at a shop and counter;
// have a synthetic item with stock whose exact code you pass in P23_CODE (enough stock for every bill).
//
// PowerShell example (type the password when asked by Read-Host -AsSecureString, so it is not kept in history):
//   $env:P23_API = "http://localhost:5210/api"; $env:P23_STORE = "c4-walkthrough"; $env:P23_EMAIL = "cashier@c4walkthrough.test"
//   $sec = Read-Host "Password" -AsSecureString; $env:P23_PASSWORD = [System.Net.NetworkCredential]::new('', $sec).Password; Remove-Variable sec; $env:P23_CODE = "<synthetic item code>"
//   node scripts/load/counter-load.mjs
//   Remove-Item Env:P23_PASSWORD
//
// Optional: P23_COUNTERS (default 4), P23_BILLS (bills per counter, default 10), P23_SEARCH (search text, default
// the first 3 letters of P23_CODE).
import { writeFileSync } from 'node:fs';
import { randomUUID } from 'node:crypto';
import os from 'node:os';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const env = (k, d) => (process.env[k] ?? d);
const API = env('P23_API', 'http://localhost:5210/api').replace(/\/$/, '');
const STORE = env('P23_STORE');
const EMAIL = env('P23_EMAIL');
const PASSWORD = env('P23_PASSWORD');
const CODE = env('P23_CODE');
const COUNTERS = Math.max(1, Number(env('P23_COUNTERS', '4')));
const BILLS = Math.max(1, Number(env('P23_BILLS', '10')));
const SEARCH = env('P23_SEARCH', (CODE ?? '').slice(0, 3));

for (const [k, v] of Object.entries({ P23_STORE: STORE, P23_EMAIL: EMAIL, P23_PASSWORD: PASSWORD, P23_CODE: CODE })) {
  if (!v) { console.error(`Missing ${k}. See the comment at the top of this file.`); process.exit(2); }
}
if (!/^https?:\/\/(localhost|127\.0\.0\.1)(:\d+)?\//.test(API + '/')) {
  console.error('This script runs only against a local system (localhost). Synthetic data only.');
  process.exit(2);
}

let token = '';
const headers = (extra = {}) => ({ 'Content-Type': 'application/json', 'X-Tenant-Slug': STORE, ...(token ? { Authorization: `Bearer ${token}` } : {}), ...extra });

async function call(method, path, body, extra = {}, signal) {
  const res = await fetch(API + path, { method, headers: headers(extra), body: body ? JSON.stringify(body) : undefined, signal });
  const text = await res.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: res.status, data };
}

const samples = { lookup: [], scanToCart: [], posting: [] };
const errors = { lookup: [], scanToCart: [], posting: [] };
async function measure(kind, fn) {
  const t = performance.now();
  try {
    const r = await fn();
    const ms = performance.now() - t;
    if (r.ok) samples[kind].push(ms); else errors[kind].push(r.why);
    return r;
  } catch (e) {
    errors[kind].push(String(e?.message ?? e));
    return { ok: false };
  }
}

const r2 = (n) => Math.round(n * 100) / 100;
function grandTotalOf(item) {
  const price = Number(item.sellingPrice);
  if (item.isTaxInclusive) return r2(price);
  return r2(price + r2(price * Number(item.gstRate) / 100));
}
function saleBody(item, total) {
  return {
    items: [{ productVariantId: item.productVariantId, quantity: 1 }],
    payments: [{ paymentMode: 'UPI', amount: total, referenceNumber: 'UPI-SYN-LOAD-' + randomUUID().slice(0, 8), operator: 'Load test' }],
  };
}
const post = (body, key, signal) => call('POST', '/sales', body, { 'Idempotency-Key': key }, signal);
// The bill-by-ID lookup returns the stored result as it was saved (property names may be "SaleId" or "saleId").
const saleIdOf = (data) => {
  if (!data || typeof data !== 'object') return undefined;
  const hit = Object.entries(data).find(([k]) => k.toLowerCase() === 'saleid');
  return hit ? hit[1] : undefined;
};

function stats(list) {
  const s = [...list].sort((a, b) => a - b);
  const pick = (p) => (s.length ? s[Math.min(Math.max(Math.ceil(p / 100 * s.length), 1), s.length) - 1] : null);
  return { count: s.length, p50Ms: pick(50) && Math.round(pick(50)), p95Ms: pick(95) && Math.round(pick(95)), maxMs: s.length ? Math.round(s[s.length - 1]) : null };
}

async function main() {
  const login = await call('POST', '/Auth/login', { email: EMAIL, password: PASSWORD, tenantSlug: STORE });
  if (login.status !== 200 || !login.data?.token) { console.error(`Sign-in failed (HTTP ${login.status}).`); process.exit(1); }
  token = login.data.token;

  const shift = await call('GET', '/shifts/current');
  if (shift.status !== 200 || !shift.data) { console.error('No open shift for this user. Open a shift at a shop and counter first.'); process.exit(1); }

  const found = await call('GET', `/product-search?searchTerm=${encodeURIComponent(CODE)}&exact=true`);
  const item = Array.isArray(found.data) && found.data.length === 1 ? found.data[0] : null;
  if (!item) { console.error('P23_CODE must match exactly one synthetic item.'); process.exit(1); }
  const total = grandTotalOf(item);
  const needed = COUNTERS * BILLS + 4;
  if (item.quantityAvailable < needed) { console.error(`The item needs at least ${needed} in stock (has ${item.quantityAvailable}).`); process.exit(1); }

  const started = new Date();
  const counter = async () => {
    for (let i = 0; i < BILLS; i++) {
      await measure('lookup', async () => {
        const r = await call('GET', `/product-search?searchTerm=${encodeURIComponent(SEARCH)}`);
        return { ok: r.status === 200, why: `HTTP ${r.status}` };
      });
      await measure('scanToCart', async () => {
        const r = await call('GET', `/product-search?searchTerm=${encodeURIComponent(CODE)}&exact=true`);
        return { ok: r.status === 200 && Array.isArray(r.data) && r.data.length === 1, why: `HTTP ${r.status}` };
      });
      await measure('posting', async () => {
        const r = await post(saleBody(item, total), randomUUID());
        return { ok: r.status === 200 && !!r.data?.saleId, why: `HTTP ${r.status} ${r.data?.code ?? ''}`.trim() };
      });
    }
  };
  await Promise.all(Array.from({ length: COUNTERS }, counter));
  const finished = new Date();

  // Exactly-once checks.
  const checks = [];
  {
    const key = randomUUID(); const body = saleBody(item, total);
    const a = await post(body, key); const b = await post(body, key);
    checks.push({ check: 'same ID sent again', ok: a.status === 200 && b.status === 200 && !!saleIdOf(a.data) && saleIdOf(a.data) === saleIdOf(b.data), detail: `HTTP ${a.status}/${b.status}, same bill ${saleIdOf(a.data) === saleIdOf(b.data)}` });
  }
  {
    const key = randomUUID(); const body = saleBody(item, total);
    const [a, b] = await Promise.all([post(body, key), post(body, key)]);
    checks.push({ check: 'same ID sent twice at once', ok: a.status === 200 && b.status === 200 && !!saleIdOf(a.data) && saleIdOf(a.data) === saleIdOf(b.data), detail: `HTTP ${a.status}/${b.status}, same bill ${saleIdOf(a.data) === saleIdOf(b.data)}` });
  }
  {
    const key = randomUUID(); const body = saleBody(item, total);
    const ctl = new AbortController();
    const lost = post(body, key, ctl.signal).catch(() => ({ status: 0 }));
    setTimeout(() => ctl.abort(), 5);
    await lost;
    await new Promise((r) => setTimeout(r, 1500));
    const again = await post(body, key);
    const check = await call('GET', `/sales/by-idempotency-key/${key}`);
    const same = !!saleIdOf(again.data) && saleIdOf(check.data) === saleIdOf(again.data);
    checks.push({ check: 'answer lost, sent again with the same ID', ok: again.status === 200 && check.status === 200 && same, detail: `HTTP ${again.status}, lookup ${check.status}, lookup finds the same bill ${same}` });
  }

  const result = {
    phase: 'W5.1-03', script: 'scripts/load/counter-load.mjs',
    environment: { api: API, node: process.version, os: `${os.type()} ${os.release()}`, cpus: os.cpus().length, memoryGb: Math.round(os.totalmem() / 1e9) },
    load: { counters: COUNTERS, billsPerCounter: BILLS, sameUserForAllCounters: true, item: { sku: item.sku, quantityAvailableAtStart: item.quantityAvailable } },
    started: started.toISOString(), finished: finished.toISOString(),
    measures: Object.fromEntries(Object.keys(samples).map((k) => [k, { ...stats(samples[k]), errors: errors[k].length, errorKinds: [...new Set(errors[k])].slice(0, 5) }])),
    exactlyOnce: checks,
    target: 'No approved target: times are recorded only (GAP-W5-002, DEC-10).',
    note: 'Times are measured by this script on the same machine as the server (network to a real counter not included). Synthetic data only.',
  };

  console.log(`\nCounter load - ${COUNTERS} counters x ${BILLS} bills, ${result.environment.os}, Node ${process.version}`);
  console.log('measure       count  errors   p50 ms   p95 ms  slowest ms');
  for (const [k, m] of Object.entries(result.measures)) {
    console.log(`${k.padEnd(12)} ${String(m.count).padStart(6)} ${String(m.errors).padStart(7)} ${String(m.p50Ms ?? '-').padStart(8)} ${String(m.p95Ms ?? '-').padStart(8)} ${String(m.maxMs ?? '-').padStart(11)}`);
  }
  for (const c of checks) console.log(`${c.ok ? 'PASS' : 'FAIL'}  ${c.check} (${c.detail})`);
  console.log(result.target);

  const file = join(dirname(fileURLToPath(import.meta.url)), `results-${started.toISOString().replace(/[:.]/g, '-')}.json`);
  writeFileSync(file, JSON.stringify(result, null, 2));
  console.log(`Saved: ${file}`);
  process.exit(checks.every((c) => c.ok) && Object.values(errors).every((e) => e.length === 0) ? 0 : 1);
}

main().catch((e) => { console.error('Load script stopped:', e?.message ?? e); process.exit(1); });
