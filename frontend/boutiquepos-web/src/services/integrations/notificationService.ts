import apiClient from '../../api/apiClient';
import type { NotificationQueueItem, NotificationStatus } from '../../types/integrations';

export const notificationService = {

  getQueue: async (status?: NotificationStatus): Promise<NotificationQueueItem[]> => {
    const response = await apiClient.get('/notifications/queue', { params: status ? { status } : undefined });
    return response.data;
  },
};
