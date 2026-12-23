// W5.1-1 (POS-13): the bills completed at this counter in this browser session, newest first, so the cashier
// can reprint one or start its return by keyboard. Only the bill's ID, number, total and time are kept (no
// customer data), in sessionStorage; the server remains the record.
export interface CounterBill { saleId: string; invoiceNumber: string; grandTotal: number; at: string }

const KEY = 'counterBills.v1';
const MAX = 20;

export function listCounterBills(): CounterBill[] {
  try {
    const raw = window.sessionStorage.getItem(KEY);
    const list = raw ? (JSON.parse(raw) as CounterBill[]) : [];
    return Array.isArray(list) ? list : [];
  } catch {
    return [];
  }
}

export function recordCounterBill(bill: CounterBill): void {
  try {
    const list = [bill, ...listCounterBills().filter((b) => b.saleId !== bill.saleId)].slice(0, MAX);
    window.sessionStorage.setItem(KEY, JSON.stringify(list));
  } catch { /* the list is a convenience only */ }
}
