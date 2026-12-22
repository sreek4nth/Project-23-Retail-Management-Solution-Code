// W4 slice 6: cross-shop delivery. W4 slice 8: postings carry an operation ID (Idempotency-Key).
import apiClient from '../../api/apiClient';
import type { CreateDeliveryInput, DeliverableBill, DeliveryPlace, DeliveryState, DeliveryTask } from '../../types/deliveries';
import { pendingSlot, sendWithOperationKey } from '../operations/operationKey';

const keyed = (key: string) => ({ headers: { 'Idempotency-Key': key } });

export const deliveriesService = {
  list: async (state?: DeliveryState, saleId?: string): Promise<DeliveryTask[]> =>
    (await apiClient.get<DeliveryTask[]>('/deliveries', { params: { state, saleId } })).data,
  bill: async (invoiceNumber: string): Promise<DeliverableBill> =>
    (await apiClient.get<DeliverableBill>('/deliveries/bill', { params: { invoiceNumber } })).data,
  places: async (saleId: string): Promise<DeliveryPlace[]> =>
    (await apiClient.get<DeliveryPlace[]>('/deliveries/places', { params: { saleId } })).data,
  create: (input: CreateDeliveryInput): Promise<DeliveryTask> =>
    sendWithOperationKey(pendingSlot('deliveryCreate', input), async key =>
      (await apiClient.post<DeliveryTask>('/deliveries', input, keyed(key))).data),
  step: (id: string, step: 'delivered' | 'failed' | 'cancel', text?: string): Promise<DeliveryTask> => {
    const body = { text: text || undefined };
    return sendWithOperationKey(pendingSlot('deliveryStep', { id, step, ...body }), async key =>
      (await apiClient.post<DeliveryTask>(`/deliveries/${id}/${step}`, body, keyed(key))).data);
  },
};
