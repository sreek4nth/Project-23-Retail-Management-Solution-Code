// W5 slice 0 (W4 review 5.4, GAP-W4-001): a shop's static UPI QR picture issued by its bank.
// Read by the counter; set or removed by the owner only. No payment is checked by showing it.
import apiClient from '../../api/apiClient';
import type { UpiQrItem } from '../../types/upiQr';

export const UPI_QR_MAX_BYTES = 300 * 1024;

export const upiQrService = {
  get: async (shopId: string): Promise<UpiQrItem> =>
    (await apiClient.get<UpiQrItem>('/payments/upi-qr', { params: { shopId } })).data,
  set: async (shopId: string, imageBase64: string, confirmPayeeVpa: string): Promise<UpiQrItem> =>
    (await apiClient.put<UpiQrItem>('/payments/upi-qr', { shopId, imageBase64, confirmPayeeVpa })).data,
  remove: async (shopId: string, reason: string): Promise<UpiQrItem> =>
    (await apiClient.delete<UpiQrItem>('/payments/upi-qr', { params: { shopId, reason } })).data,
};

/** Reads a chosen file as base64 (without the "data:" prefix). Refuses anything but PNG/JPEG up to 300 KB. */
export function readPicture(file: File): Promise<string> {
  if (!['image/png', 'image/jpeg'].includes(file.type)) return Promise.reject(new Error('Choose a PNG or JPEG picture.'));
  if (file.size > UPI_QR_MAX_BYTES) return Promise.reject(new Error('The picture is too large: at most 300 KB.'));
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onerror = () => reject(new Error('The picture could not be read.'));
    reader.onload = () => {
      const text = String(reader.result ?? '');
      resolve(text.includes(',') ? text.slice(text.indexOf(',') + 1) : text);
    };
    reader.readAsDataURL(file);
  });
}
