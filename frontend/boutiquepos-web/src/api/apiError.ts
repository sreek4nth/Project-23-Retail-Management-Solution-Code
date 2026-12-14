// C4: readable server error messages. The API returns either a plain string body
// or { error, code }. Without this, screens showed axios's generic
// "Request failed with status code 400" instead of the server's reason.
import axios from 'axios';

export interface ApiErrorInfo {
  message: string;
  code?: string;
  status?: number;
}

export function getApiError(err: unknown, fallback = 'Something went wrong. Please try again.'): ApiErrorInfo {
  if (axios.isAxiosError(err)) {
    const status = err.response?.status;
    const data = err.response?.data as unknown;
    if (typeof data === 'string' && data.trim()) return { message: data, status };
    if (data && typeof data === 'object') {
      const d = data as { error?: unknown; code?: unknown; title?: unknown; errors?: Record<string, string[]> };
      if (typeof d.error === 'string' && d.error.trim())
        return { message: d.error, code: typeof d.code === 'string' ? d.code : undefined, status };
      if (d.errors) {
        const first = Object.values(d.errors).flat()[0];
        if (first) return { message: first, status };
      }
      if (typeof d.title === 'string') return { message: d.title, status };
    }
    if (status === 401) return { message: 'Your session has expired. Please sign in again.', status };
    if (status === 403) return { message: 'You do not have permission to do this.', status };
    if (!err.response) return { message: 'Cannot reach the POS server. Check that it is running.', status };
  }
  return { message: err instanceof Error && err.message ? err.message : fallback };
}
