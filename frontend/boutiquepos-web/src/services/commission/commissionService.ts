// W5 slice 1 (NR-19): painters, bill links, commission rule versions, statements and manual payouts.
// Link and payout carry an operation ID (Idempotency-Key); a lost answer becomes UncertainResult.
import apiClient from '../../api/apiClient';
import type { CommissionBasis, CommissionRuleItem, PainterItem, PainterStatement, PayCommissionInput } from '../../types/commission';
import { pendingSlot, sendWithOperationKey } from '../operations/operationKey';

const keyed = (key: string) => ({ headers: { 'Idempotency-Key': key } });

export const commissionService = {
  painters: async (includeInactive = false): Promise<PainterItem[]> =>
    (await apiClient.get<PainterItem[]>('/painters', { params: { includeInactive } })).data,
  savePainter: async (input: { painterId?: string; name: string; mobile?: string; note?: string; isActive: boolean }): Promise<PainterItem> =>
    (await apiClient.post<PainterItem>('/painters', input)).data,
  statement: async (painterId: string): Promise<PainterStatement> =>
    (await apiClient.get<PainterStatement>(`/painters/${painterId}/statement`)).data,
  pay: (painterId: string, input: PayCommissionInput): Promise<PainterStatement> => {
    const body = { ...input };
    return sendWithOperationKey(pendingSlot(`commissionPay:${painterId}`, body), async (key) =>
      (await apiClient.post<PainterStatement>(`/painters/${painterId}/payouts`, body, keyed(key))).data);
  },
  link: (saleId: string, painterId: string): Promise<PainterItem> => {
    const body = { saleId, painterId };
    return sendWithOperationKey(pendingSlot('painterLink', body), async (key) =>
      (await apiClient.post<PainterItem>('/painters/link', body, keyed(key))).data);
  },
  rules: async (): Promise<CommissionRuleItem[]> => (await apiClient.get<CommissionRuleItem[]>('/commission/rules')).data,
  setRule: async (basis: CommissionBasis, ratePercent: number, note?: string): Promise<CommissionRuleItem> =>
    (await apiClient.post<CommissionRuleItem>('/commission/rules', { basis, ratePercent, note })).data,
};

export const basisLabel: Record<CommissionBasis, string> = {
  Stopped: 'Stopped (no commission)',
  TaxableValue: 'Percent of the bill value before GST',
  BillTotal: 'Percent of the bill total with GST',
};

export const kindLabel: Record<string, string> = {
  Earned: 'Earned on bill',
  ReturnAdjustment: 'Taken back: return',
  VoidAdjustment: 'Taken back: bill voided',
  Payout: 'Paid',
};
