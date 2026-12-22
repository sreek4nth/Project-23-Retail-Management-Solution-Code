// W4 slice 4 (NR-18; W4-03): matches GET /api/daybook and /api/expenses.
export type ExpenseMode = 'Cash' | 'UPI' | 'Card';

export interface ExpenseItem {
  expenseId: string;
  shopId: string | null;
  legalEntityId: string | null;
  businessDate: string;
  recordedAt: string;
  category: string;
  description: string | null;
  amount: number;
  paymentMode: ExpenseMode;
  reference: string | null;
  recordedBy: string;
  fromDrawer: boolean;
}

export interface RecordExpenseInput {
  shopId?: string;
  category: string;
  description?: string;
  amount: number;
  paymentMode: ExpenseMode;
  reference?: string;
}

export interface DayBookLine { key: string; label: string; amount: number }

export interface DayBookShift {
  shiftId: string;
  cashier: string;
  status: 'Open' | 'Closed';
  openingFloat: number;
  closeVersion: number | null;
  closedAt: string | null;
  expectedCash: number | null;
  countedCash: number | null;
  variance: number | null;
  varianceReason: string | null;
}

export interface DayBookCloseItem {
  closeId: string;
  version: number;
  closedAt: string;
  closedBy: string;
  note: string | null;
  expectedCash: number;
  countedCash: number | null;
  variance: number | null;
}

export interface DayBookLatePosting { kind: string; detail: string; amount: number; at: string }
export interface DayBookChange { key: string; label: string; atClose: number; now: number }

export interface DayBookReport {
  shopId: string;
  shopCode: string;
  shopName: string;
  legalEntityId: string | null;
  legalEntityName: string;
  businessDate: string;
  timezoneId: string;
  cutoffLocal: string;
  generatedAt: string;
  status: 'Open' | 'Closed' | 'ChangedAfterClose';
  drawer: DayBookLine[];
  nonCash: DayBookLine[];
  credit: DayBookLine[];
  expectedCash: number;
  countedCash: number | null;
  variance: number | null;
  openShifts: number;
  shifts: DayBookShift[];
  expenses: ExpenseItem[];
  closes: DayBookCloseItem[];
  latePostings: DayBookLatePosting[];
  changes: DayBookChange[];
}
