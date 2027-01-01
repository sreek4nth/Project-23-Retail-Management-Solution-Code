import apiClient from '../../api/apiClient';

// ENH-16 / REQ-08: the number the next saved bill would get (read only on the server, nothing reserved).
export const invoiceNumberService = {
  next: async (): Promise<string | null> => {
    const res = await apiClient.get('/sales/next-invoice-number');
    return res.data?.nextInvoiceNumber ?? null;
  },
};
