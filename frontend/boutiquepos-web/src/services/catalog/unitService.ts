// W1 slice 6a: units list (PCS, BOX, KG ...).
import apiClient from '../../api/apiClient';
import type { Unit, UnitFormData } from '../../types/units';

export const unitService = {
  // isActive: true = active only, false = inactive only, undefined = all.
  getAll: (isActive?: boolean) => apiClient.get<Unit[]>('/units', { params: { isActive } }),

  create: (data: UnitFormData) => apiClient.post<Unit>('/units', data),

  update: (id: string, data: Omit<UnitFormData, 'code'>) => apiClient.put<Unit>(`/units/${id}`, data),

  setActive: (id: string, isActive: boolean) => apiClient.put<Unit>(`/units/${id}/active`, { isActive }),
};
