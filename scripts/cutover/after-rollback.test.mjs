// W7-2 (review Finding B): positive and negative regression for the after-rollback sheet and reconciliation.
// Run: node --test scripts/cutover/   (no server, no network: two stub servers stand for the preserved and restored databases).
import test from 'node:test';
import assert from 'node:assert/strict';
import { client, listAfterRollback, compareAfterReentry, RESULT } from './after-rollback-core.mjs';

const CUT = new Date('2026-12-28T05:25:00Z');
const SALE = {
  saleId: 's-118', invoiceNumber: 'INV/26-27/0118', grandTotal: 300, customerName: null, voidedAt: null,
  items: [{ sku: 'W7REH-01', productName: 'W7 Rehearsal Paint', quantity: 1, unitPrice: 300, lineTotal: 300 }],
  payments: [{ paymentMode: 'Cash', amount: 300 }],
};
const opSale = (over = {}) => ({ operationKey: 'k-118', operationType: 'CompleteSale', typeName: 'Sale', status: 'Posted', startedAt: '2026-12-28T05:38:00Z', lastAttemptAt: '2026-12-28T05:38:01Z', recordKind: 'sale', recordId: 's-118', reference: 'INV/26-27/0118', shopName: 'C1 - main shop', userName: 'Walkthrough Cashier', ...over });
const audit = (id, action, at, over = {}) => ({ id, action, occurredAt: at, entityType: 'Sale', entityId: null, description: action, userRole: 'Cashier', ...over });

function stub(state) {
  return async (url, init) => {
    const u = new URL(url);
    const p = u.pathname;
    const json = (status, body) => ({ status, json: async () => body });
    if (p === '/api/Auth/login') return json(200, { token: 't', role: state.role ?? 'BoutiqueOwner' });
    if (p === '/api/operations') {
      const search = u.searchParams.get('search');
      const from = u.searchParams.get('from');
      let items = state.ops ?? [];
      if (search) items = items.filter((o) => o.operationKey === search);
      else if (from) items = items.filter((o) => new Date(o.lastAttemptAt) >= new Date(from));
      return json(200, { items, totalCount: items.length });
    }
    if (p === '/api/audit-log') return json(200, { items: state.audit ?? [], totalCount: (state.audit ?? []).length });
    if (p.startsWith('/api/sales/')) { const s = (state.sales ?? {})[p.split('/').pop()]; return s ? json(200, s) : json(404, {}); }
    if (p === '/api/returns/by-invoice-number/items') {
      const id = (state.byInvoice ?? {})[u.searchParams.get('invoiceNumber')];
      return id ? json(200, { saleId: id }) : json(404, 'Sale not found.');
    }
    if (p === '/api/inventory/current-stock') return json(200, state.stock ?? []);
    return json(404, {});
  };
}
const pair = async (oldState, newState) => {
  const oldC = client('http://localhost:5299', 'c4', stub(oldState));
  const newC = client('http://localhost:5210', 'c4', stub(newState));
  await oldC.signIn('o', 'p'); await newC.signIn('o', 'p');
  return { oldC, newC };
};
const OLD = () => ({
  ops: [opSale(), { ...opSale({ operationKey: 'k-early', recordId: 's-100', startedAt: '2026-12-28T05:24:50Z', lastAttemptAt: '2026-12-28T05:25:10Z', reference: 'INV/26-27/0117' }) }],
  audit: [
    audit('a1', 'ShiftOpened', '2026-12-28T05:30:00Z', { entityType: 'Shift', entityId: 'sh-1' }),
    audit('a2', 'InvoiceGenerated', '2026-12-28T05:38:01Z', { entityId: 's-118' }),
    audit('a3', 'UserLoggedIn', '2026-12-28T05:29:00Z', { entityType: 'User' }),
    audit('a0', 'StockEntryAdded', '2026-12-28T05:20:00Z'),
  ],
  sales: { 's-118': SALE },
  stock: [{ sku: 'W7REH-01', quantityOnHand: 9 }],
});
// The restored database has the early posting (made before the backup finished) but not the later ones.
const NEW = () => ({ ops: [{ ...opSale({ operationKey: 'k-early', recordId: 's-100', lastAttemptAt: '2026-12-28T05:24:59Z' }) }], audit: [], stock: [{ sku: 'W7REH-01', quantityOnHand: 10 }] });

test('list: the lost bill with items and tenders; shift action kept; sign-in and the bill\'s own audit row left out', async () => {
  const { oldC, newC } = await pair(OLD(), NEW());
  const sheet = await listAfterRollback({ oldC, newC, cutoff: CUT });
  assert.equal(sheet.sales.length, 1);
  assert.equal(sheet.sales[0].invoiceNumber, 'INV/26-27/0118');
  assert.deepEqual(sheet.sales[0].tenders, { Cash: 300 });
  assert.equal(sheet.sales[0].items[0].sku, 'W7REH-01');
  assert.deepEqual(sheet.otherActions.map((a) => a.action), ['ShiftOpened']);
  assert.equal(sheet.accessEvents, 1);
  assert.equal(sheet.alreadyInRestored.operations, 1, 'the posting found by key in the restored database is not re-entered');
  assert.deepEqual(sheet.totals, { bills: 1, grandTotal: 300, tenders: { Cash: 300 }, quantityBySku: { 'W7REH-01': 1 } });
});

test('list: a voided bill is listed but not counted for re-entry; a failed posting is listed to confirm', async () => {
  const old = OLD();
  old.sales['s-118'] = { ...SALE, voidedAt: '2026-12-28T05:40:00Z' };
  old.ops.push(opSale({ operationKey: 'k-fail', status: 'Failed', recordId: null, reference: null }));
  const { oldC, newC } = await pair(old, NEW());
  const sheet = await listAfterRollback({ oldC, newC, cutoff: CUT });
  assert.equal(sheet.sales[0].voided, true);
  assert.equal(sheet.totals.bills, 0);
  assert.match(sheet.otherOperations[0].note, /status Failed/);
});

test('list: refuses a non-owner sign-in (the whole business must be visible)', async () => {
  await assert.rejects(pair({ ...OLD(), role: 'StoreManager' }, NEW()), /not an owner/);
});

async function sheetAnd(newAfterReentry, { noOtherActions = false } = {}) {
  const { oldC, newC } = await pair(OLD(), NEW());
  const sheet = await listAfterRollback({ oldC, newC, cutoff: CUT });
  if (noOtherActions) sheet.otherActions = [];
  const p = await pair(OLD(), newAfterReentry);
  return compareAfterReentry({ sheet, oldC: p.oldC, newC: p.newC });
}
const reentered = (saleOver = {}, extra = {}) => ({
  ops: [opSale({ operationKey: 'k-new-1', recordId: 'n-1', lastAttemptAt: '2026-12-28T06:00:00Z' })],
  audit: [], sales: { 'n-1': { ...SALE, saleId: 'n-1', ...saleOver } }, byInvoice: { 'INV/26-27/0118': 'n-1' },
  stock: [{ sku: 'W7REH-01', quantityOnHand: 9 }], ...extra,
});

test('compare: re-entered with the same number, total, items and tenders -> RECONCILED (bills only)', async () => {
  const r = await sheetAnd(reentered(), { noOtherActions: true });
  assert.equal(r.result, RESULT.RECONCILED);
  assert.equal(r.bills[0].result, 'MATCH');
  assert.equal(r.stock[0].result, 'MATCH');
  assert.equal(r.tenders.same, true);
});

test('compare: bills reconciled but a shift action is on the sheet -> NEEDS_SIGNOFF', async () => {
  const r = await sheetAnd(reentered());
  assert.equal(r.result, RESULT.NEEDS_SIGNOFF);
  assert.equal(r.manualItems, 1);
});

test('compare: not re-entered -> NOT_RECONCILED (and the stock still differs)', async () => {
  const r = await sheetAnd({ ops: [], audit: [], stock: [{ sku: 'W7REH-01', quantityOnHand: 10 }] });
  assert.equal(r.result, RESULT.NOT_RECONCILED);
  assert.equal(r.bills[0].result, 'NOT_REENTERED');
  assert.equal(r.stock[0].result, 'DIFFERENT');
});

test('compare: the number was given to a different bill (another item or total) -> MISMATCH, NOT_RECONCILED', async () => {
  const r = await sheetAnd(reentered({ grandTotal: 1200, items: [{ sku: 'PRA001', quantity: 1, unitPrice: 1200, lineTotal: 1200 }] }), { noOtherActions: true });
  assert.equal(r.bills[0].result, 'MISMATCH');
  assert.match(r.bills[0].detail, /total 1200 vs 300; items differ/);
  assert.equal(r.result, RESULT.NOT_RECONCILED);
});

test('compare: paid by UPI instead of cash is a MISMATCH (tenders)', async () => {
  const r = await sheetAnd(reentered({ payments: [{ paymentMode: 'UPI', amount: 300 }] }), { noOtherActions: true });
  assert.equal(r.bills[0].result, 'MISMATCH');
  assert.equal(r.result, RESULT.NOT_RECONCILED);
});

test('compare: a new bill made before reconciliation is EXTRA -> NOT_RECONCILED', async () => {
  const n = reentered();
  n.ops.push(opSale({ operationKey: 'k-new-2', recordId: 'n-2', reference: 'INV/26-27/0119', lastAttemptAt: '2026-12-28T06:05:00Z' }));
  const r = await sheetAnd(n, { noOtherActions: true });
  assert.equal(r.extraBills.length, 1);
  assert.equal(r.result, RESULT.NOT_RECONCILED);
});

test('compare: stock of a sheet item differs (another movement not re-entered) -> NOT_RECONCILED', async () => {
  const r = await sheetAnd(reentered({}, { stock: [{ sku: 'W7REH-01', quantityOnHand: 8 }] }), { noOtherActions: true });
  assert.equal(r.stock[0].result, 'DIFFERENT');
  assert.equal(r.result, RESULT.NOT_RECONCILED);
});
