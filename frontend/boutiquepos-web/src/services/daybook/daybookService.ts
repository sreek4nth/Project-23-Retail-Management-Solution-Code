// W4 slice 4 (NR-18; W4-03): shop expenses and the DayBook.
import apiClient from '../../api/apiClient';
import type { DayBookReport, ExpenseItem, RecordExpenseInput, TenderItem, TenderList } from '../../types/daybook';

export const daybookService = {
  get: async (shopId: string, date: string): Promise<DayBookReport> => {
    const { data } = await apiClient.get<DayBookReport>('/daybook', { params: { shopId, date } });
    return data;
  },
  close: async (shopId: string, businessDate: string, note?: string): Promise<DayBookReport> => {
    const { data } = await apiClient.post<DayBookReport>('/daybook/close', { shopId, businessDate, note: note || undefined });
    return data;
  },
  recordExpense: async (input: RecordExpenseInput): Promise<ExpenseItem> => {
    const { data } = await apiClient.post<ExpenseItem>('/expenses', input);
    return data;
  },
  // W4 slice 5: UPI/card payments of the day and their check against the statement.
  getTenders: async (shopId: string, date: string): Promise<TenderList> => {
    const { data } = await apiClient.get<TenderList>('/tenders', { params: { shopId, date } });
    return data;
  },
  checkTender: async (input: { sourceType: string; sourceId: string; state: 'Matched' | 'Exception'; settlementReference?: string; note?: string }): Promise<TenderItem> => {
    const { data } = await apiClient.post<TenderItem>('/tenders/check', input);
    return data;
  },
};
