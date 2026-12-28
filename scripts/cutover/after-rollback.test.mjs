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
    // W7-3: stock per place (paged) and the balance reports. state.stock is the main shop's stock unless
    // state.placeStock is given; a godown with its own stock can be added; state.broken makes one answer bad.
    const places = state.places ?? [{ kind: 'Shop', locationId: 'c1', code: 'C1', label: 'C1 - main shop' }, { kind: 'Godown', locationId: 'g1', code: 'G1', label: 'G1 - godown' }];
    if (p === '/api/stock-places') return state.broken === 'places' ? json(500, {}) : json(200, places);
    const m = p.match(/^\/api\/stock-places\/(\w+)\/([\w-]+)\/stock$/);
    if (m) {
      const key = `${m[1]}:${m[2]}`;
      const all = (state.placeStock ?? { 'Shop:c1': (state.stock ?? []).map((s) => ({ sku: s.sku, quantityHere: s.quantityOnHand })) })[key] ?? [];
      const page = Number(u.searchParams.get('page')), size = Number(u.searchParams.get('pageSize'));
      let items = all.slice((page - 1) * size, page * size);
      if (state.broken === 'stockRow') items = items.map(({ sku }) => ({ sku }));
      const totalCount = state.broken === 'stockTotal' ? all.length + 5 : all.length;
      return json(200, { items, totalCount });
    }
    if (p === '/api/reports/customer-balances') return json(200, { rows: state.customers ?? [] });
    if (p === '/api/reports/supplier-payables') return state.broken === 'suppliers' ? json(403, {}) : json(200, { rows: state.suppliers ?? [] });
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

// ---- W7-3 (review of the W7 corrections, GAP-W7-002 residual) ----
test('W7-3: stock is compared per place for every item: a godown difference in a non-bill item is NOT_RECONCILED', async () => {
  const goods = (q) => ({ 'Shop:c1': [{ sku: 'W7REH-01', quantityHere: 9 }], 'Godown:g1': [{ sku: 'PRA001', quantityHere: q }] });
  const { oldC, newC } = await pair(OLD(), NEW());
  const sheet = await listAfterRollback({ oldC, newC, cutoff: CUT });
  sheet.otherActions = [];
  const p = await pair({ ...OLD(), placeStock: goods(5) }, { ...reentered(), placeStock: goods(0) });
  const r = await compareAfterReentry({ sheet, oldC: p.oldC, newC: p.newC });
  const row = r.stock.find((s) => s.sku === 'PRA001');
  assert.deepEqual([row.place, row.preserved, row.restored, row.result], ['G1 - godown', 5, 0, 'DIFFERENT']);
  assert.equal(r.stockCheck.status, 'DIFFERENT');
  assert.equal(r.result, RESULT.NOT_RECONCILED);
  const ok = await pair({ ...OLD(), placeStock: goods(5) }, { ...reentered(), placeStock: goods(5) });
  const r2 = await compareAfterReentry({ sheet, oldC: ok.oldC, newC: ok.newC });
  assert.equal(r2.result, RESULT.RECONCILED);
  assert.equal(r2.stockCheck.places, 2);
});

test('W7-3: the same quantity in the wrong place is a difference (not hidden by the total)', async () => {
  const { oldC, newC } = await pair(OLD(), NEW());
  const sheet = await listAfterRollback({ oldC, newC, cutoff: CUT });
  sheet.otherActions = [];
  const p = await pair({ ...OLD(), placeStock: { 'Shop:c1': [{ sku: 'W7REH-01', quantityHere: 9 }] } },
    { ...reentered(), placeStock: { 'Godown:g1': [{ sku: 'W7REH-01', quantityHere: 9 }] } });
  const r = await compareAfterReentry({ sheet, oldC: p.oldC, newC: p.newC });
  assert.equal(r.stock.filter((s) => s.result === 'DIFFERENT').length, 2);
  assert.equal(r.result, RESULT.NOT_RECONCILED);
});

test('W7-3: unavailable or malformed stock answers can never reconcile', async () => {
  for (const broken of ['places', 'stockRow', 'stockTotal']) {
    const r = await sheetAnd({ ...reentered(), broken }, { noOtherActions: true });
    assert.equal(r.stockCheck.status, 'UNAVAILABLE', broken);
    assert.equal(r.result, RESULT.NOT_RECONCILED, broken);
  }
});

test('W7-3: customer dues and supplier payables are compared; a difference or an unavailable report is NOT_RECONCILED', async () => {
  const cust = (b) => [{ customerId: 'cu-1', name: 'Synthetic Customer', postedBalance: b }];
  const { oldC, newC } = await pair(OLD(), NEW());
  const sheet = await listAfterRollback({ oldC, newC, cutoff: CUT });
  sheet.otherActions = [];
  const p1 = await pair({ ...OLD(), customers: cust(500) }, { ...reentered(), customers: cust(0) });
  const r1 = await compareAfterReentry({ sheet, oldC: p1.oldC, newC: p1.newC });
  assert.equal(r1.balances.find((b) => b.name === 'customer dues').status, 'DIFFERENT');
  assert.equal(r1.result, RESULT.NOT_RECONCILED);
  const p2 = await pair({ ...OLD(), customers: cust(500) }, { ...reentered(), customers: cust(500), broken: 'suppliers' });
  const r2 = await compareAfterReentry({ sheet, oldC: p2.oldC, newC: p2.newC });
  assert.equal(r2.balances.find((b) => b.name === 'supplier payables').status, 'UNAVAILABLE');
  assert.equal(r2.result, RESULT.NOT_RECONCILED);
});

test('W7-3: an incomplete list stops the run (no silent omission by paging)', async () => {
  const fake = (answers) => {
    let i = 0;
    return { root: 'http://x', call: async () => answers[Math.min(i++, answers.length - 1)] };
  };
  const { pages } = await import('./after-rollback-core.mjs');
  await assert.rejects(pages(fake([{ status: 200, data: { items: [1, 2], totalCount: 5 } }, { status: 200, data: { items: [], totalCount: 5 } }]), '/x', 2, 'list'), /empty but only 2 of 5/);
  await assert.rejects(pages(fake([{ status: 200, data: { items: [1] } }]), '/x', 2, 'list'), /no total count/);
  await assert.rejects(pages(fake([{ status: 200, data: { items: [1, 2], totalCount: 4 } }, { status: 200, data: { items: [3, 4], totalCount: 6 } }]), '/x', 2, 'list'), /total changed/);
  await assert.rejects(pages(fake([{ status: 500, data: null }]), '/x', 2, 'list'), /HTTP 500/);
  await assert.rejects(pages(fake([{ status: 200, data: { items: [1, 2], totalCount: 9 } }]), '/x', 2, 'list', 3), /more than 3 pages/);
  assert.deepEqual(await pages(fake([{ status: 200, data: { items: [1, 2], totalCount: 3 } }, { status: 200, data: { items: [3], totalCount: 3 } }]), '/x', 2, 'list'), [1, 2, 3]);
  const r = await sheetAnd({ ...reentered(), broken: 'stockTotal' }, { noOtherActions: true });
  assert.match(r.stockCheck.detail, /empty but only/);
});
