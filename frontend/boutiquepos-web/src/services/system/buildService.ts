// W7-0 (W7-03, G-03): which server build is running (source revision and environment). Any signed-in user.
import apiClient from '../../api/apiClient';

export interface BuildIdentity { revision: string; environment: string }

export const buildService = {
  /** Never throws: null when the server cannot be asked. */
  get: async (): Promise<BuildIdentity | null> => {
    try {
      const { data } = await apiClient.get<BuildIdentity>('/system/build');
      return data && typeof data.revision === 'string' ? data : null;
    } catch {
      return null;
    }
  },
};
