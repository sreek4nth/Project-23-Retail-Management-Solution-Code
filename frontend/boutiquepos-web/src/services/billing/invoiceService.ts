import apiClient from '../../api/apiClient';

export const invoiceService = {
  /** TEMPORARY — calls the Module 3.6 test endpoint. Replaced by completeSale() in Module 3.7. */
  getNextInvoiceNumber: (): Promise<{ data: { invoiceNumber: string } }> =>
    apiClient.get('/test-invoice/next'),
};