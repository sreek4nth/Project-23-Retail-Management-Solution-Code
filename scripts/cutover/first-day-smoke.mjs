#!/usr/bin/env node
// W7-0 (W7-03, UX-08; W7-01 rehearsal): first-day smoke check against a running local system.
// Read-only: it signs in and reads; it posts no bill, stock or money. A sale and a shift close are done by hand
// (docs/w7/W7_First_Day_Checklist.md), because they change the books.
//   1. server ready and database connected;
//   2. the running build is the expected release commit (P23_EXPECT_SHA), read after sign-in;
//   3. for each role given: sign-in works, the role is the expected one, its shop context (my-scope) is listed;
//   4. denied path: a manager and a cashier are refused the owner-only staff list (403); the owner gets it (200).
// Results go to scripts/cutover/smoke-results-<time>.json (no password, no token, no customer data).
//
// PowerShell (passwords typed hidden; leave a role out by not setting its email):
//   $env:P23_API = "http://localhost:5210/api"; $env:P23_STORE = "c4-walkthrough"
//   $env:P23_EXPECT_SHA = (git rev-parse HEAD)
//   $env:P23_OWNER_EMAIL = "owner@c4walkthrough.test";     $s = Read-Host "Owner password" -AsSecureString;   $env:P23_OWNER_PASSWORD = [System.Net.NetworkCredential]::new('', $s).Password
//   $env:P23_MANAGER_EMAIL = "manager@c4walkthrough.test"; $s = Read-Host "Manager password" -AsSecureString; $env:P23_MANAGER_PASSWORD = [System.Net.NetworkCredential]::new('', $s).Password
//   $env:P23_CASHIER_EMAIL = "cashier@c4walkthrough.test"; $s = Read-Host "Cashier password" -AsSecureString; $env:P23_CASHIER_PASSWORD = [System.Net.NetworkCredential]::new('', $s).Password
//   Remove-Variable s
//   node scripts/cutover/first-day-smoke.mjs
//   Remove-Item Env:P23_OWNER_PASSWORD, Env:P23_MANAGER_PASSWORD, Env:P23_CASHIER_PASSWORD -ErrorAction SilentlyContinue
import { writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { apiBase, client, env, required } from '../load/lib.mjs';

const api = apiBase();
const { P23_STORE: store } = required(['P23_STORE']);
const expectSha = (env('P23_EXPECT_SHA', '') || '').trim().toLowerCase();
const roles = [
  { key: 'OWNER', expectRole: 'BoutiqueOwner', staffList: 200 },
  { key: 'MANAGER', expectRole: 'StoreManager', staffList: 403 },
  { key: 'CASHIER', expectRole: 'Cashier', staffList: 403 },
].filter((r) => env(`P23_${r.key}_EMAIL`));
if (!roles.length) { console.error('Set at least P23_OWNER_EMAIL and P23_OWNER_PASSWORD. See the comment at the top.'); process.exit(2); }

const checks = [];
const add = (id, what, result, detail) => { checks.push({ id, what, result, detail }); console.log(`${result.padEnd(12)} ${id.padEnd(16)} ${what}${detail ? ' - ' + detail : ''}`); };

// 1. readiness (anonymous)
const root = api.replace(/\/api$/, '');
try {
  const r = await fetch(root + '/health/ready');
  const body = await r.json().catch(() => ({}));
  add('ready', 'server ready, database connected', r.status === 200 && body.database === 'connected' ? 'PASS' : 'FAIL', `HTTP ${r.status}`);
} catch (e) {
  add('ready', 'server ready, database connected', 'FAIL', `no answer (${e.code ?? e.message})`);
}

let buildChecked = false;
for (const role of roles) {
  const email = env(`P23_${role.key}_EMAIL`);
  const password = env(`P23_${role.key}_PASSWORD`);
  const tag = role.key.toLowerCase();
  if (!password) { add(`${tag}.signin`, `${tag} sign-in`, 'NOT_RUN', `P23_${role.key}_PASSWORD not set`); continue; }
  const c = client(api, store);   // its own token, so each role's calls carry that role's sign-in
  const login = await c.signIn(email, password, { exit: false });
  if (login.failed !== undefined) { add(`${tag}.signin`, `${tag} sign-in`, 'FAIL', `HTTP ${login.failed}`); continue; }
  add(`${tag}.signin`, `${tag} sign-in`, 'PASS', '');
  add(`${tag}.role`, `${tag} role is ${role.expectRole}`, login.role === role.expectRole ? 'PASS' : 'FAIL', `got ${login.role}`);

  if (!buildChecked) {
    buildChecked = true;
    const b = await c.call('GET', '/system/build');
    const rev = String(b.data?.revision ?? '');
    if (b.status !== 200) add('build', 'running build = release commit', 'FAIL', `HTTP ${b.status}`);
    else if (!expectSha) add('build', 'running build = release commit', 'NOT_VERIFIED', `running ${rev} (${b.data?.environment}); set P23_EXPECT_SHA to compare`);
    else add('build', 'running build = release commit', rev === expectSha ? 'PASS' : 'FAIL', `running ${rev} (${b.data?.environment}), expected ${expectSha}`);
  }

  const scope = await c.call('GET', '/organization/my-scope');
  const shops = Array.isArray(scope.data?.shops) ? scope.data.shops : [];
  const shopText = scope.data?.allShops ? `all shops (${shops.length})` : shops.map((s) => `${s.code} ${s.name}`).join(', ') || 'no shop';
  add(`${tag}.shops`, `${tag} shop context`, scope.status === 200 ? (shops.length || scope.data?.allShops ? 'PASS' : 'CHECK') : 'FAIL',
    scope.status === 200 ? shopText : `HTTP ${scope.status}`);

  const staff = await c.call('GET', '/organization/staff/accounts');
  add(`${tag}.denied`, `${tag}: staff list (owner only) -> ${role.staffList}`, staff.status === role.staffList ? 'PASS' : 'FAIL', `HTTP ${staff.status}`);
}

const fail = checks.filter((x) => x.result === 'FAIL').length;
const out = {
  script: 'first-day-smoke.mjs (W7-03)', at: new Date().toISOString(), api: root, store, expectedRevision: expectSha || null,
  note: 'Read-only smoke. A sale and a shift close are checked by hand (W7_First_Day_Checklist.md). Synthetic data only in rehearsal.',
  checks, result: fail ? 'FAIL' : 'PASS (read-only checks)',
};
const file = join(dirname(fileURLToPath(import.meta.url)), `smoke-results-${out.at.replace(/[:.]/g, '-')}.json`);
writeFileSync(file, JSON.stringify(out, null, 2));
console.log(`\n${out.result}. Saved ${file}`);
process.exit(fail ? 1 : 0);
