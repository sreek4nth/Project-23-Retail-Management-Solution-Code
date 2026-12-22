// W4 slice 6: cross-shop delivery.
import apiClient from '../../api/apiClient';
import type { CreateDeliveryInput, DeliverableBill, DeliveryPlace, DeliveryState, DeliveryTask } from '../../types/deliveries';

export const deliveriesService = {
  list: async (state?: DeliveryState, saleId?: string): Promise<DeliveryTask[]> =>
    (await apiClient.get<DeliveryTask[]>('/deliveries', { params: { state, saleId } })).data,
  bill: async (invoiceNumber: string): Promise<DeliverableBill> =>
    (await apiClient.get<DeliverableBill>('/deliveries/bill', { params: { invoiceNumber } })).data,
  places: async (saleId: string): Promise<DeliveryPlace[]> =>
    (await apiClient.get<DeliveryPlace[]>('/deliveries/places', { params: { saleId } })).data,
  create: async (input: CreateDeliveryInput): Promise<DeliveryTask> =>
    (await apiClient.post<DeliveryTask>('/deliveries', input)).data,
  step: async (id: string, step: 'delivered' | 'failed' | 'cancel', text?: string): Promise<DeliveryTask> =>
    (await apiClient.post<DeliveryTask>(`/deliveries/${id}/${step}`, { text: text || undefined })).data,
};
