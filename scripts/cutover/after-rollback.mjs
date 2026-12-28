#!/usr/bin/env node
// W7-2 (review Finding B): what happened after the rollback point, and is it all re-entered?
// Two servers, both read-only for this script, signed in as an OWNER (the whole business must be visible):
//   P23_OLD_API  the PRESERVED pre-rollback database, on an isolated server (e.g. http://localhost:5299/api)
//   P23_NEW_API  the RESTORED database the shop will trade on       (e.g. http://localhost:5210/api)
//   P23_CUTOFF   the rollback point: the "Ran at (UTC)" of the backup that was restored, e.g. 2026-12-28T05:25:00Z
//                (an earlier time is safe: anything already in the restored database is recognised and left out)
//
//   node scripts/cutover/after-rollback.mjs list      -> after-rollback-sheet-<time>.json and .csv (the re-entry sheet)
//   node scripts/cutover/after-rollback.mjs compare <sheet.json>
//        -> after-rollback-compare-<time>.json; exit 0 RECONCILED, 2 NEEDS_SIGNOFF, 1 NOT_RECONCILED
// W7-3: stock is compared per shop and godown for every item, customer dues and supplier payables for every row; a
// list or report that cannot be read completely gives NOT_RECONCILED (exit 1).
// Procedure and sign-off: docs/w7/W7_After_Rollback_Reconciliation.md. Files hold no password or token; the sheet holds
// bill details (customer names and mobiles of the bills to re-enter): keep it with the shop's records, never in Git.
import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { client, listAfterRollback, compareAfterReentry, RESULT } from './after-rollback-core.mjs';

const env = (k) => (process.env[k] ?? '').trim();
const local = (u, name) => {
  let url;
  try { url = new URL(u); } catch { console.error(`${name} is not a URL.`); process.exit(2); }
  if (!['localhost', '127.0.0.1'].includes(url.hostname)) { console.error(`${name} must be a local server (localhost).`); process.exit(2); }
  return u.replace(/\/$/, '').replace(/\/api$/, '');
};
const mode = process.argv[2];
if (!['list', 'compare'].includes(mode)) { console.error('Use: after-rollback.mjs list | compare <sheet.json>'); process.exit(2); }
for (const k of ['P23_OLD_API', 'P23_NEW_API', 'P23_STORE', 'P23_OWNER_EMAIL', 'P23_OWNER_PASSWORD'])
  if (!env(k)) { console.error(`${k} is not set.`); process.exit(2); }
const oldRoot = local(env('P23_OLD_API'), 'P23_OLD_API');
const newRoot = local(env('P23_NEW_API'), 'P23_NEW_API');
if (oldRoot === newRoot) { console.error('P23_OLD_API and P23_NEW_API must be two different servers.'); process.exit(2); }

const oldC = client(oldRoot, env('P23_STORE'));
const newC = client(newRoot, env('P23_STORE'));
await oldC.signIn(env('P23_OWNER_EMAIL'), env('P23_OWNER_PASSWORD'));
await newC.signIn(env('P23_OWNER_EMAIL'), env('P23_OWNER_PASSWORD'));
const here = dirname(fileURLToPath(import.meta.url));
const stamp = new Date().toISOString().replace(/[:.]/g, '-');

if (mode === 'list') {
  const cutoff = new Date(env('P23_CUTOFF'));
  if (Number.isNaN(cutoff.getTime())) { console.error('P23_CUTOFF is not a date-time (use the backup\'s "Ran at (UTC)", e.g. 2026-12-28T05:25:00Z).'); process.exit(2); }
  let sheet;
  try { sheet = await listAfterRollback({ oldC, newC, cutoff }); } catch (e) {
    console.error(`No sheet written - could not read everything: ${e.message}`);
    process.exit(1);
  }
  const file = join(here, `after-rollback-sheet-${stamp}`);
  writeFileSync(`${file}.json`, JSON.stringify(sheet, null, 2));
  const q = (v) => `"${String(v ?? '').replace(/"/g, '""')}"`;
  const rows = [['seq', 'time', 'kind', 'reference / invoice', 'shop', 'user', 'amount', 'tenders', 'items or description', 're-entered as', 'by', 'checked'].map(q).join(',')];
  let n = 0;
  const all = [
    ...sheet.sales.map((s) => ({ t: s.startedAt, r: [s.time, s.voided ? 'Sale (VOIDED - do not re-enter)' : 'Sale', s.invoiceNumber, s.shop, s.user, s.grandTotal, Object.entries(s.tenders).map(([m, v]) => `${m} ${v}`).join(' + '), s.items.map((i) => `${i.sku} x ${i.quantity} @ ${i.unitPrice}`).join('; ')] })),
    ...sheet.otherOperations.map((o) => ({ t: o.startedAt, r: [o.time, o.type, o.reference, o.shop, o.user, '', '', o.note ?? o.operationKey] })),
    ...sheet.otherActions.map((a) => ({ t: a.occurredAt, r: [a.time, a.action, a.entityType, '', a.userRole, '', '', a.description] })),
  ].sort((a, b) => new Date(a.t) - new Date(b.t));
  for (const x of all) rows.push([++n, ...x.r, '', '', ''].map(q).join(','));
  writeFileSync(`${file}.csv`, rows.join('\r\n') + '\r\n');
  console.log(`Rollback point ${sheet.cutoffIst}. Lost after it: ${sheet.sales.length} bill(s) (${sheet.totals.bills} to re-enter, total ${sheet.totals.grandTotal}), ${sheet.otherOperations.length} other posting(s), ${sheet.otherActions.length} other action(s); ${sheet.accessEvents} sign-in / print event(s) need nothing.`);
  console.log(`Already in the restored database (left out): ${sheet.alreadyInRestored.operations} posting(s), ${sheet.alreadyInRestored.auditRows} audit row(s).`);
  for (const s of sheet.sales) console.log(`  ${s.time}  ${s.invoiceNumber}  ${s.grandTotal}  ${s.voided ? 'VOIDED' : ''}`);
  console.log(`Re-enter in this order, BEFORE any new bill. Sheet: ${file}.csv (print it) and ${file}.json (for compare).`);
  process.exit(0);
}

const sheetFile = process.argv[3];
if (!sheetFile) { console.error('Give the sheet: after-rollback.mjs compare <after-rollback-sheet-...json>'); process.exit(2); }
const sheet = JSON.parse(readFileSync(sheetFile, 'utf8'));
let res;
try { res = await compareAfterReentry({ sheet, oldC, newC }); } catch (e) {
  // W7-3: a list that cannot be read completely is never a reconciliation.
  console.error(`NOT_RECONCILED - could not read everything: ${e.message}`);
  process.exit(1);
}
for (const b of res.bills) console.log(`${b.result.padEnd(14)} ${b.invoiceNumber}  ${b.detail}`);
for (const e of res.extraBills) console.log(`EXTRA          ${e.reference ?? e.operationKey}  a bill made after the rollback point that is not on the sheet`);
console.log(`Stock per shop / godown: ${res.stockCheck.status} (${res.stockCheck.detail})`);
for (const s of res.stock) console.log(`${s.result.padEnd(14)} stock ${s.sku} at ${s.place}: preserved ${s.preserved}, restored ${s.restored}`);
for (const b of res.balances) {
  console.log(`${b.name[0].toUpperCase() + b.name.slice(1)}: ${b.status} (${b.detail})`);
  for (const d of b.differences) console.log(`DIFFERENT      ${b.name}: ${d.name} ${d.field} preserved ${d.preserved}, restored ${d.restored}`);
}
console.log(`Tenders: sheet ${JSON.stringify(res.tenders.sheet)}, re-entered ${JSON.stringify(res.tenders.reentered)} - ${res.tenders.same ? 'same' : 'DIFFERENT'}`);
console.log(res.note);
const file = join(here, `after-rollback-compare-${stamp}.json`);
writeFileSync(file, JSON.stringify({ at: new Date().toISOString(), sheet: sheetFile, ...res }, null, 2));
console.log(`\n${res.result}. Saved ${file}`);
process.exit(res.result === RESULT.RECONCILED ? 0 : res.result === RESULT.NEEDS_SIGNOFF ? 2 : 1);
