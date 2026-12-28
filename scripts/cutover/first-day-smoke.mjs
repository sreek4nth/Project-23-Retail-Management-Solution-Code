#!/usr/bin/env node
// W7-0 / W7-2 (W7-03, UX-08; review Finding A): release smoke check against a running local system.
// Read-only: it signs in and reads; it posts no bill, stock or money. A sale and a shift close are checked by hand
// (docs/w7/W7_First_Day_Checklist.md). The rules are in smoke-core.mjs:
//   the release PASS needs EVERY mandatory check PASS; anything missing, not run or not verified gives INCOMPLETE.
// Exit code: 0 PASS, 1 FAIL, 2 INCOMPLETE. Results go to scripts/cutover/smoke-results-<time>.json
// (no password, no token, no customer data).
//
// PowerShell (passwords typed hidden). Required: OWNER, MANAGER, CASHIER. W7-3: a role the approved release does not
// have is left out only by naming it in P23_OMIT_ROLES (OWNER never); an empty role list is a FAIL.
//   $env:P23_API = "http://localhost:5210/api"; $env:P23_STORE = "c4-walkthrough"
//   $env:P23_SHOP_INVENTORY = "C1,S2"                   # EVERY approved shop code of the organization (to reconcile ALL)
//   $env:P23_EXPECT_SHA = (git rev-parse HEAD)          # the approved release commit, full 40 characters
//   $env:P23_OWNER_EMAIL = "owner@c4walkthrough.test";     $env:P23_OWNER_SHOPS = "ALL"
//   $env:P23_MANAGER_EMAIL = "manager@c4walkthrough.test"; $env:P23_MANAGER_SHOPS = "C1"   # approved shop codes
//   $env:P23_CASHIER_EMAIL = "cashier@c4walkthrough.test"; $env:P23_CASHIER_SHOPS = "C1"
//   $s = Read-Host "Owner password" -AsSecureString;   $env:P23_OWNER_PASSWORD = [System.Net.NetworkCredential]::new('', $s).Password
//   $s = Read-Host "Manager password" -AsSecureString; $env:P23_MANAGER_PASSWORD = [System.Net.NetworkCredential]::new('', $s).Password
//   $s = Read-Host "Cashier password" -AsSecureString; $env:P23_CASHIER_PASSWORD = [System.Net.NetworkCredential]::new('', $s).Password
//   Remove-Variable s
//   node scripts/cutover/first-day-smoke.mjs
//   Remove-Item Env:P23_OWNER_PASSWORD, Env:P23_MANAGER_PASSWORD, Env:P23_CASHIER_PASSWORD -ErrorAction SilentlyContinue
import { writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { apiBase } from '../load/lib.mjs';
import { planFromEnv, runSmoke, RESULT } from './smoke-core.mjs';

const root = apiBase().replace(/\/api$/, '');
const plan = planFromEnv(process.env);
const print = (c) => console.log(`${c.result.padEnd(12)} ${(c.mandatory ? 'M' : 'o')} ${c.id.padEnd(16)} ${c.what}${c.detail ? ' - ' + c.detail : ''}`);
console.log('M = mandatory for the release PASS, o = optional diagnostic\n');
const { checks, result } = await runSmoke({ root, plan, log: print });

const notPass = checks.filter((c) => c.mandatory && c.result !== 'PASS');
const out = {
  script: 'first-day-smoke.mjs (W7-03, W7-2 mandatory acceptance, W7-3 role and inventory binding)', at: new Date().toISOString(), api: root, store: plan.store,
  expectedRevision: plan.expectSha || null,
  requiredRoles: plan.roles.filter((r) => r.required).map((r) => r.key),
  omittedRoles: (process.env.P23_OMIT_ROLES ?? '').split(',').map((r) => r.trim().toUpperCase()).filter(Boolean),
  approvedShopInventory: plan.shopInventory,
  configErrors: plan.configErrors,
  approvedShops: Object.fromEntries(plan.roles.map((r) => [r.key, r.expectShops ? (r.expectShops.all ? 'ALL' : r.expectShops.codes) : null])),
  note: 'Read-only smoke. Release PASS only when every mandatory check is PASS. A sale and a shift close are checked by hand (W7_First_Day_Checklist.md).',
  checks, result,
};
const file = join(dirname(fileURLToPath(import.meta.url)), `smoke-results-${out.at.replace(/[:.]/g, '-')}.json`);
writeFileSync(file, JSON.stringify(out, null, 2));
console.log(`\n${result}${notPass.length ? ` - mandatory not PASS: ${notPass.map((c) => `${c.id} (${c.result})`).join(', ')}` : ' - every mandatory check passed'}`);
console.log(`Saved ${file}`);
process.exit(result === RESULT.PASS ? 0 : result === RESULT.FAIL ? 1 : 2);
