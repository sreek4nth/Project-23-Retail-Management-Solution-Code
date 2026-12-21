// W2 slice 5 (GAP-W1-035, GAP-W1-007): what happens when the server refuses a request.
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { onResponseError, FORBIDDEN_EVENT, LOGIN_EXPIRED_PATH } from './apiClient';

const refusal = (status: number, url = '/reports/sales') => ({ response: { status }, config: { url } });

describe('apiClient refusals (W2 slice 5)', () => {
  beforeEach(() => {
    localStorage.clear();
    localStorage.setItem('token', 'old-token');
    localStorage.setItem('user', '{"email":"owner@demo.test"}');
    localStorage.setItem('tenantSlug', 'demo-paints');
  });

  it('401: removes the saved login, keeps the Store ID and goes to the login page', async () => {
    const location = { pathname: '/reports/sales', assign: vi.fn() };
    await expect(onResponseError(refusal(401), location)).rejects.toBeTruthy();
    expect(localStorage.getItem('token')).toBeNull();
    expect(localStorage.getItem('user')).toBeNull();
    expect(localStorage.getItem('tenantSlug')).toBe('demo-paints');
    expect(location.assign).toHaveBeenCalledWith(LOGIN_EXPIRED_PATH);
  });

  it('401 from the login request itself (wrong password) stays on the login page', async () => {
    const location = { pathname: '/login', assign: vi.fn() };
    await expect(onResponseError(refusal(401, '/Auth/login'), location)).rejects.toBeTruthy();
    expect(location.assign).not.toHaveBeenCalled();
    expect(localStorage.getItem('token')).toBe('old-token');
  });

  it('403: tells the top bar, keeps the login', async () => {
    const heard = vi.fn();
    window.addEventListener(FORBIDDEN_EVENT, heard);
    const location = { pathname: '/reports/sales', assign: vi.fn() };
    await expect(onResponseError(refusal(403), location)).rejects.toBeTruthy();
    window.removeEventListener(FORBIDDEN_EVENT, heard);
    expect(heard).toHaveBeenCalledTimes(1);
    expect(location.assign).not.toHaveBeenCalled();
    expect(localStorage.getItem('token')).toBe('old-token');
  });
});
