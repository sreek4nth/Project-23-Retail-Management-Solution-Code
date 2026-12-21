import axios from 'axios';

const apiClient = axios.create({
  baseURL: import.meta.env.VITE_API_URL || 'http://localhost:5210/api',
  headers: {
    'Content-Type': 'application/json',
  },
});

apiClient.interceptors.request.use((config) => {
  const token = localStorage.getItem('token');
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }

  const tenantSlug = localStorage.getItem('tenantSlug');
  if (tenantSlug) {
    config.headers['X-Tenant-Slug'] = tenantSlug;
  }

  return config;
});

// W2 slice 5 (GAP-W1-035, GAP-W1-007): what the screens do when the server refuses.
// 401 = the login has ended (expired or the server no longer accepts it): the saved login is
// removed and the browser goes to the login page with a message. The Store ID is kept.
// Unfinished-operation keys (sessionStorage) are kept, so a retry after login still replays.
// 403 = the user may not do this: the top bar shows a notice; the page keeps its own message.
export const FORBIDDEN_EVENT = 'rms:forbidden';
export const LOGIN_EXPIRED_PATH = '/login?expired=1';

export function onSessionExpired(location: Pick<Location, 'pathname' | 'assign'> = window.location) {
  localStorage.removeItem('token');
  localStorage.removeItem('user');
  if (!location.pathname.startsWith('/login')) location.assign(LOGIN_EXPIRED_PATH);
}

export function onResponseError(error: unknown, location?: Pick<Location, 'pathname' | 'assign'>) {
  const e = error as { response?: { status?: number }; config?: { url?: string } } | undefined;
  const status = e?.response?.status;
  const url = e?.config?.url ?? '';
  if (status === 401 && !/auth\/login/i.test(url)) onSessionExpired(location);
  if (status === 403) window.dispatchEvent(new CustomEvent(FORBIDDEN_EVENT, { detail: url }));
  return Promise.reject(error);
}

apiClient.interceptors.response.use((response) => response, (error) => onResponseError(error));

export default apiClient;
