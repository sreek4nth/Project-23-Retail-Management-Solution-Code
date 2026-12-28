// W7-2 (review of W7, Finding B - MANDATORY_GATE): transactions after the rollback point.
// After a rollback the business done after the rollback point is not in the restored database. This module
//   list:    reads the PRESERVED pre-rollback database (an isolated server on it) and the RESTORED one, both read-only,
//            and lists every keyed posting and every audited business action that is in the old one but not in the
//            restored one: the re-entry sheet, in time order, with the bills' items, tenders and invoice numbers;
//   compare: after the bills are re-entered on the restored system, checks each one against the original (same
//            invoice number, same total, same items, same tenders), finds bills made outside the sheet, and compares
//            stock of the items concerned. Normal trading resumes only on RECONCILED (or NEEDS_SIGNOFF signed).
// W7-3 (review of the W7 corrections, GAP-W7-002 residual): lists are read completely or the run stops; stock is
//            compared per shop and godown for every item; customer dues and supplier payables are compared; any
//            unavailable or malformed answer gives NOT_RECONCILED.
// Read-only: GET requests and sign-in only. Pure module: fetch is injected; files and exit are in after-rollback.mjs.

// Audit actions that are not business to re-enter (sign-ins, prints, diagnostics). Counted, not listed for re-entry.
export const ACCESS_ACTIONS = new Set([
  'UserLoggedIn', 'LoginFailed', 'LoginRefusedLocked', 'AccountLocked', 'SupportAccessRefused',
  'InvoicePrinted', 'InvoiceReprinted', 'InvoiceShareOpened', 'PrintTested', 'DiagnosticExported', 'DiagnosticDenied',
]);
export const RESULT = { RECONCILED: 'RECONCILED', NEEDS_SIGNOFF: 'NEEDS_SIGNOFF', NOT_RECONCILED: 'NOT_RECONCILED' };

export function client(root, store, fetchImpl = fetch) {
  let token = null;
  async function call(method, path, body) {
    const r = await fetchImpl(root + path, {
      method,
      headers: { 'Content-Type': 'application/json', 'X-Tenant-Slug': store, ...(token ? { Authorization: `Bearer ${token}` } : {}) },
      body: body ? JSON.stringify(body) : undefined,
    });
    let data = null;
    try { data = await r.json(); } catch { /* not JSON */ }
    return { status: r.status, data };
  }
  async function signIn(email, password) {
    const r = await call('POST', '/api/Auth/login', { email, password, tenantSlug: store });
    if (r.status !== 200 || !r.data?.token) throw new Error(`sign-in at ${root} failed (HTTP ${r.status})`);
    if (r.data.role !== 'BoutiqueOwner') throw new Error(`sign-in at ${root} is not an owner (${r.data.role}); the whole business must be visible`);
    token = r.data.token;
  }
  return { call, signIn, root };
}

// W7-3 (GAP-W7-002 residual): a list is accepted only when it is complete. Any page that is not HTTP 200 with an
// items array and a numeric totalCount, a short page before the total is reached, or a list longer than the page cap
// stops the run with an error: an incomplete list can never give a reconciled result.
export async function pages(c, path, pageSize, label, maxPages = 1000) {
  const out = [];
  let total = null;
  for (let page = 1; ; page++) {
    if (page > maxPages) throw new Error(`${label} at ${c.root}: more than ${maxPages} pages; list not complete`);
    const sep = path.includes('?') ? '&' : '?';
    const r = await c.call('GET', `${path}${sep}page=${page}&pageSize=${pageSize}`);
    if (r.status !== 200) throw new Error(`${label} at ${c.root}: HTTP ${r.status}`);
    if (!Array.isArray(r.data?.items) || !Number.isInteger(r.data?.totalCount) || r.data.totalCount < 0)
      throw new Error(`${label} at ${c.root}: unexpected answer (no items list or no total count)`);
    if (total === null) total = r.data.totalCount;
    else if (r.data.totalCount !== total) throw new Error(`${label} at ${c.root}: the total changed while reading (${total} -> ${r.data.totalCount}); run again when nothing is being posted`);
    out.push(...r.data.items);
    if (out.length >= total) break;
    if (r.data.items.length === 0) throw new Error(`${label} at ${c.root}: page ${page} is empty but only ${out.length} of ${total} were read`);
  }
  if (out.length !== total) throw new Error(`${label} at ${c.root}: read ${out.length}, expected ${total}`);
  return out;
}

/** Keyed postings and audited actions at or after `cutoff` (Date) on one server. */
export async function after(c, cutoff) {
  const iso = cutoff.toISOString();
  // The server filters on the last attempt time (at or after the cutoff), so a posting started just before the
  // rollback point and finished after it is included.
  const ops = await pages(c, `/api/operations?from=${encodeURIComponent(iso)}`, 100, 'operation list');
  const dayBefore = new Date(cutoff.getTime() - 24 * 3600 * 1000).toISOString();
  const audit = (await pages(c, `/api/audit-log?fromDate=${encodeURIComponent(dayBefore)}`, 200, 'audit log'))
    .filter((a) => new Date(a.occurredAt) >= cutoff);
  return { ops, audit };
}

const ist = (d) => new Date(new Date(d).getTime() + 330 * 60000).toISOString().replace('T', ' ').slice(0, 19) + ' IST';
const money = (n) => Math.round(Number(n ?? 0) * 100) / 100;
const itemsOf = (sale) => (sale?.items ?? []).map((i) => ({ sku: i.sku, name: i.productName, quantity: Number(i.quantity), unitPrice: money(i.unitPrice), lineTotal: money(i.lineTotal) }));
const tendersOf = (sale) => {
  const t = {};
  for (const p of sale?.payments ?? []) t[p.paymentMode] = money((t[p.paymentMode] ?? 0) + Number(p.amount));
  return t;
};

/** Builds the re-entry sheet from the preserved (old) and restored (new) servers. */
export async function listAfterRollback({ oldC, newC, cutoff }) {
  const [o, n] = await Promise.all([after(oldC, cutoff), after(newC, cutoff)]);
  const newKeys = new Set(n.ops.map((x) => x.operationKey));
  const newAudit = new Set(n.audit.map((x) => x.id));

  // A key missing from the restored list may still be there with an earlier attempt time: ask for it by key.
  const lostOps = [];
  let foundByKey = 0;
  for (const x of o.ops.filter((y) => !newKeys.has(y.operationKey))) {
    const r = await newC.call('GET', `/api/operations?search=${encodeURIComponent(x.operationKey)}&page=1&pageSize=10`);
    if (r.status !== 200) throw new Error(`operation lookup at ${newC.root}: HTTP ${r.status}`);
    if ((r.data?.items ?? []).some((i) => i.operationKey === x.operationKey && i.status === 'Posted')) foundByKey++;
    else lostOps.push(x);
  }
  const sales = [];
  const otherOperations = [];
  for (const op of lostOps.sort((a, b) => new Date(a.startedAt) - new Date(b.startedAt))) {
    if (op.status !== 'Posted') { otherOperations.push({ ...brief(op), note: `status ${op.status}: confirm on the old system whether it was saved` }); continue; }
    if (op.recordKind === 'sale' && op.recordId) {
      const s = await oldC.call('GET', `/api/sales/${op.recordId}`);
      if (s.status !== 200) { otherOperations.push({ ...brief(op), note: `bill details not readable (HTTP ${s.status})` }); continue; }
      sales.push({
        ...brief(op), saleId: op.recordId, invoiceNumber: s.data.invoiceNumber, voided: !!s.data.voidedAt,
        customer: s.data.customerName ?? s.data.customerReference ?? null, customerMobile: s.data.customerMobile ?? null,
        grandTotal: money(s.data.grandTotal), tenders: tendersOf(s.data), items: itemsOf(s.data),
      });
    } else otherOperations.push(brief(op));
  }
  const coveredIds = new Set(lostOps.map((x) => x.recordId).filter(Boolean));
  const lostAudit = o.audit.filter((a) => !newAudit.has(a.id));
  const otherActions = lostAudit
    .filter((a) => !ACCESS_ACTIONS.has(a.action) && !(a.entityId && coveredIds.has(a.entityId)))
    .sort((a, b) => new Date(a.occurredAt) - new Date(b.occurredAt))
    .map((a) => ({ time: ist(a.occurredAt), occurredAt: a.occurredAt, action: a.action, entityType: a.entityType, entityId: a.entityId, description: a.description, userRole: a.userRole }));
  const accessEvents = lostAudit.filter((a) => ACCESS_ACTIONS.has(a.action)).length;

  const totals = { bills: sales.filter((s) => !s.voided).length, grandTotal: 0, tenders: {}, quantityBySku: {} };
  for (const s of sales.filter((x) => !x.voided)) {
    totals.grandTotal = money(totals.grandTotal + s.grandTotal);
    for (const [m, v] of Object.entries(s.tenders)) totals.tenders[m] = money((totals.tenders[m] ?? 0) + v);
    for (const i of s.items) totals.quantityBySku[i.sku] = (totals.quantityBySku[i.sku] ?? 0) + i.quantity;
  }
  return {
    cutoff: cutoff.toISOString(), cutoffIst: ist(cutoff), oldServer: oldC.root, newServer: newC.root,
    sales, otherOperations, otherActions, accessEvents, totals,
    alreadyInRestored: { operations: o.ops.length - lostOps.length, auditRows: o.audit.length - lostAudit.length },
  };
}

function brief(op) {
  return { time: ist(op.startedAt), startedAt: op.startedAt, type: op.typeName ?? op.operationType, status: op.status, operationKey: op.operationKey, reference: op.reference ?? null, shop: op.shopName ?? null, counter: op.counterName ?? null, user: op.userName ?? null };
}

const sameItems = (a, b) => {
  const k = (l) => l.map((i) => `${i.sku}|${i.quantity}|${i.unitPrice}`).sort().join(';');
  return k(a) === k(b);
};
const sameTenders = (a, b) => {
  const k = (t) => Object.entries(t).filter(([, v]) => v !== 0).sort().map(([m, v]) => `${m}=${v}`).join(';');
  return k(a) === k(b);
};

/** Checks the re-entered bills on the restored system against the sheet; compares stock with the preserved system. */
export async function compareAfterReentry({ sheet, oldC, newC }) {
  const cutoff = new Date(sheet.cutoff);
  const bills = [];
  const reenteredIds = new Set();
  for (const s of sheet.sales.filter((x) => !x.voided)) {
    const look = await newC.call('GET', `/api/returns/by-invoice-number/items?invoiceNumber=${encodeURIComponent(s.invoiceNumber)}`);
    if (look.status !== 200 || !look.data?.saleId) { bills.push({ invoiceNumber: s.invoiceNumber, result: 'NOT_REENTERED', detail: 'no bill with this number on the restored system' }); continue; }
    const got = await newC.call('GET', `/api/sales/${look.data.saleId}`);
    if (got.status !== 200) { bills.push({ invoiceNumber: s.invoiceNumber, result: 'NOT_REENTERED', detail: `HTTP ${got.status}` }); continue; }
    reenteredIds.add(look.data.saleId);
    const items = itemsOf(got.data);
    const tenders = tendersOf(got.data);
    const diffs = [];
    if (money(got.data.grandTotal) !== s.grandTotal) diffs.push(`total ${money(got.data.grandTotal)} vs ${s.grandTotal}`);
    if (!sameItems(items, s.items)) diffs.push('items differ');
    if (!sameTenders(tenders, s.tenders)) diffs.push('tenders differ');
    bills.push({ invoiceNumber: s.invoiceNumber, result: diffs.length ? 'MISMATCH' : 'MATCH', detail: diffs.join('; ') || 'same number, total, items and tenders', newSaleId: look.data.saleId });
  }

  // Bills on the restored system after the rollback point that are not re-entries from the sheet.
  const { ops } = await after(newC, cutoff);
  const extra = ops.filter((o) => o.recordKind === 'sale' && o.status === 'Posted' && !reenteredIds.has(o.recordId))
    .map((o) => ({ time: ist(o.startedAt), reference: o.reference, operationKey: o.operationKey }));

  // W7-3: stock is compared per shop and godown for EVERY item (not only the bills' items), and customer dues and
  // supplier payables are compared for every customer and supplier. A missing or malformed answer is UNAVAILABLE and
  // can never reconcile.
  const stockCheck = await compareStockByPlace(oldC, newC, new Set(Object.keys(sheet.totals.quantityBySku ?? {})));
  const balances = await compareBalances(oldC, newC);
  const stock = stockCheck.rows;

  const tenders = {};
  for (const b of bills.filter((x) => x.result === 'MATCH')) {
    const s = sheet.sales.find((x) => x.invoiceNumber === b.invoiceNumber);
    for (const [m, v] of Object.entries(s.tenders)) tenders[m] = money((tenders[m] ?? 0) + v);
  }
  const salesOk = bills.every((b) => b.result === 'MATCH') && extra.length === 0
    && stockCheck.status === 'MATCH' && balances.every((b) => b.status === 'MATCH');
  const manual = sheet.otherOperations.length + sheet.otherActions.length;
  const result = !salesOk ? RESULT.NOT_RECONCILED : manual ? RESULT.NEEDS_SIGNOFF : RESULT.RECONCILED;
  return {
    result, bills, extraBills: extra, stock, stockCheck: { status: stockCheck.status, detail: stockCheck.detail, places: stockCheck.places, itemsCompared: stockCheck.itemsCompared }, balances,
    tenders: { sheet: sheet.totals.tenders, reentered: tenders, same: sameTenders(sheet.totals.tenders, tenders) },
    manualItems: manual,
    note: manual ? `${manual} non-bill item(s) on the sheet (shift, cash, stock, collections, supplier or settings actions) must be re-entered and ticked by hand before the owner signs; the shift cash and day book are checked by hand (W7_After_Rollback_Reconciliation.md section 5).` : 'Nothing but bills was lost.',
  };
}

const num = (v) => (typeof v === 'number' && Number.isFinite(v) ? v : null);

/** Stock at every shop and godown on both systems, every item. Result MATCH, DIFFERENT or UNAVAILABLE. */
export async function compareStockByPlace(oldC, newC, sheetSkus = new Set()) {
  const unavailable = (detail) => ({ status: 'UNAVAILABLE', detail, rows: [], places: 0, itemsCompared: 0 });
  const read = async (c) => {
    const pl = await c.call('GET', '/api/stock-places');
    if (pl.status !== 200 || !Array.isArray(pl.data)) throw new Error(`stock places at ${c.root}: ${pl.status === 200 ? 'unexpected answer' : `HTTP ${pl.status}`}`);
    const places = new Map();
    for (const p of pl.data) {
      if (!p?.kind || !p?.locationId) throw new Error(`stock places at ${c.root}: a place without kind or id`);
      const rows = await pages(c, `/api/stock-places/${encodeURIComponent(p.kind)}/${p.locationId}/stock`, 200, `stock at ${p.label ?? p.code}`);
      const q = new Map();
      for (const r of rows) {
        const n = num(r?.quantityHere);
        if (!r?.sku || n === null) throw new Error(`stock at ${p.label ?? p.code} at ${c.root}: a row without SKU or quantity`);
        q.set(r.sku, n);
      }
      places.set(`${p.kind}:${p.locationId}`, { label: p.label ?? p.code, q });
    }
    return places;
  };
  let o, n;
  try { [o, n] = await Promise.all([read(oldC), read(newC)]); } catch (e) { return unavailable(e.message); }
  if (o.size === 0) return unavailable('no shop or godown returned by the preserved system');
  const rows = [];
  let compared = 0;
  for (const key of [...new Set([...o.keys(), ...n.keys()])].sort()) {
    const a = o.get(key), b = n.get(key);
    const label = (a ?? b).label;
    if (!a || !b) { rows.push({ place: label, sku: '*', preserved: a ? 'present' : 'missing', restored: b ? 'present' : 'missing', result: 'DIFFERENT' }); continue; }
    for (const sku of [...new Set([...a.q.keys(), ...b.q.keys()])].sort()) {
      compared++;
      const x = a.q.get(sku) ?? 0, y = b.q.get(sku) ?? 0;
      if (x !== y || sheetSkus.has(sku)) rows.push({ place: label, sku, preserved: x, restored: y, result: x === y ? 'MATCH' : 'DIFFERENT' });
    }
  }
  const diff = rows.filter((r) => r.result !== 'MATCH').length;
  return { status: diff ? 'DIFFERENT' : 'MATCH', detail: `${o.size} place(s), ${compared} item-place(s) compared, ${diff} different`, rows, places: o.size, itemsCompared: compared };
}

/** Customer dues and supplier payables, every row, on both systems. */
export async function compareBalances(oldC, newC) {
  const specs = [
    { name: 'customer dues', path: '/api/reports/customer-balances', id: 'customerId', fields: ['postedBalance'] },
    { name: 'supplier payables', path: '/api/reports/supplier-payables', id: 'supplierId', fields: ['payableBalance', 'unbilledReceiptValue'] },
  ];
  const out = [];
  for (const s of specs) {
    const read = async (c) => {
      const r = await c.call('GET', s.path);
      if (r.status !== 200 || !Array.isArray(r.data?.rows)) throw new Error(`${s.name} at ${c.root}: ${r.status === 200 ? 'unexpected answer' : `HTTP ${r.status}`}`);
      const m = new Map();
      for (const row of r.data.rows) {
        const vals = s.fields.map((f) => num(row?.[f]));
        if (!row?.[s.id] || vals.some((v) => v === null)) throw new Error(`${s.name} at ${c.root}: a row without id or amount`);
        m.set(row[s.id], { name: row.name, vals });
      }
      return m;
    };
    let a, b;
    try { [a, b] = await Promise.all([read(oldC), read(newC)]); } catch (e) { out.push({ name: s.name, status: 'UNAVAILABLE', detail: e.message, differences: [] }); continue; }
    const differences = [];
    for (const id of new Set([...a.keys(), ...b.keys()])) {
      const x = a.get(id), y = b.get(id);
      const xv = x?.vals ?? s.fields.map(() => 0), yv = y?.vals ?? s.fields.map(() => 0);
      s.fields.forEach((f, i) => { if (money(xv[i]) !== money(yv[i])) differences.push({ name: (x ?? y).name, field: f, preserved: money(xv[i]), restored: money(yv[i]) }); });
    }
    out.push({ name: s.name, status: differences.length ? 'DIFFERENT' : 'MATCH', detail: `${new Set([...a.keys(), ...b.keys()]).size} compared, ${differences.length} different`, differences });
  }
  return out;
}
