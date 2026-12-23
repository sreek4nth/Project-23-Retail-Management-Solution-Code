// W5 slice 1 (NR-19): painter commission - a mechanism only (DEC-08 not approved).
export interface PainterItem {
  painterId: string;
  name: string;
  mobile?: string | null;
  note?: string | null;
  isActive: boolean;
  balance?: number | null;
  earned?: number | null;
  adjusted?: number | null;
  paid?: number | null;
  linkedBills?: number | null;
}

export type CommissionBasis = 'Stopped' | 'TaxableValue' | 'BillTotal';

export interface CommissionRuleItem {
  ruleId: string;
  version: number;
  basis: CommissionBasis;
  ratePercent: number;
  effectiveFrom: string;
  note?: string | null;
  setBy: string;
}

export interface CommissionEntryItem {
  entryId: string;
  kind: 'Earned' | 'ReturnAdjustment' | 'VoidAdjustment' | 'Payout';
  occurredAt: string;
  document?: string | null;
  ruleVersion?: number | null;
  baseAmount: number;
  amount: number;
  shopId?: string | null;
}

export interface PainterStatement {
  painter: PainterItem;
  entries: CommissionEntryItem[];
  moreEntries: boolean;
  currentRule?: CommissionRuleItem | null;
  unearnedBills: number;
}

export interface PayCommissionInput {
  amount: number;
  paymentMode: 'Cash' | 'UPI';
  reference?: string;
  note?: string;
  shopId?: string;
}
