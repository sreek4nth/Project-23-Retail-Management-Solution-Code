// W5.1-2a (W5.1-02; HW-02, HW-03, HW-07, HW-08): scanner and printer profiles.
import apiClient from '../../api/apiClient';

export type DeviceKind = 'Scanner' | 'Printer';

export interface DeviceProfile {
  id: string; kind: DeviceKind; alias: string; model: string; connection: string;
  driverNotes?: string | null; browserOs?: string | null;
  shopId?: string | null; shopName?: string | null; counterId?: string | null; counterName?: string | null;
  scannerPrefix?: string | null; scannerSuffix?: string | null; scannerTerminator: 'Enter' | 'Tab'; duplicateWindowMs: number;
  paperLayout?: string | null; version: number; isActive: boolean;
  lastTestAt?: string | null; lastTestOutcome?: 'Passed' | 'Failed' | null; lastTestNote?: string | null; updatedAt?: string | null;
}

export interface SaveDeviceProfile {
  id?: string; expectedVersion?: number; kind: DeviceKind; alias: string; model: string; connection: string;
  driverNotes?: string; browserOs?: string; shopId?: string | null; counterId?: string | null;
  scannerPrefix?: string; scannerSuffix?: string; scannerTerminator?: 'Enter' | 'Tab'; duplicateWindowMs?: number;
  paperLayout?: string; isActive: boolean;
}

export interface MyCounterDevices { scanner?: DeviceProfile | null; printer?: DeviceProfile | null }

export const devicesService = {
  list: () => apiClient.get<DeviceProfile[]>('/devices'),
  myCounter: () => apiClient.get<MyCounterDevices>('/devices/my-counter'),
  save: (body: SaveDeviceProfile) => apiClient.post<DeviceProfile>('/devices', body),
  recordTest: (id: string, outcome: 'Passed' | 'Failed', note?: string) => apiClient.post<DeviceProfile>(`/devices/${id}/test`, { outcome, note }),
};
