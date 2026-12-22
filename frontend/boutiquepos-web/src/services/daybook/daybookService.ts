// W4 slice 4/5 (NR-18, CTL-06): shop expenses, the DayBook and UPI/card payment checks.
// W4 slice 8: postings carry an operation ID (Idempotency-Key); a lost answer becomes UncertainResult.
import apiClient from '../../api/apiClient';
import type { DayBookReport, ExpenseItem, RecordExpenseInput, TenderItem, TenderList } from '../../types/daybook';
import { pendingSlot, sendWithOperationKey } from '../operations/operationKey';

const keyed = (key: string) => ({ headers: { 'Idempotency-Key': key } });

export const daybookService = {
  get: async (shopId: string, date: string): Promise<DayBookReport> => {
    const { data } = await apiClient.get<DayBookReport>('/daybook', { params: { shopId, date } });
    return data;
  },
  close: (shopId: string, businessDate: string, note?: string): Promise<DayBookReport> => {
    const body = { shopId, businessDate, note: note || undefined };
    return sendWithOperationKey(pendingSlot('daybookClose', body), async key =>
      (await apiClient.post<DayBookReport>('/daybook/close', body, keyed(key))).data);
  },
  recordExpense: (input: RecordExpenseInput): Promise<ExpenseItem> =>
    sendWithOperationKey(pendingSlot('expense', input), async key =>
      (await apiClient.post<ExpenseItem>('/expenses', input, keyed(key))).data),
  getTenders: async (shopId: string, date: string): Promise<TenderList> => {
    const { data } = await apiClient.get<TenderList>('/tenders', { params: { shopId, date } });
    return data;
  },
  checkTender: (input: { sourceType: string; sourceId: string; state: 'Matched' | 'Exception'; settlementReference?: string; note?: string }): Promise<TenderItem> =>
    sendWithOperationKey(pendingSlot('tender', input), async key =>
      (await apiClient.post<TenderItem>('/tenders/check', input, keyed(key))).data),
};
