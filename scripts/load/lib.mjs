// W6-3: shared helpers for the local load scripts (local system and synthetic data only).
// The password is read from P23_PASSWORD and is never printed or written; results hold no token or customer data.
export const env = (k, d) => (process.env[k] ?? d);

export function apiBase() {
  const api = env('P23_API', 'http://localhost:5210/api').replace(/\/$/, '');
  if (!/^https?:\/\/(localhost|127\.0\.0\.1)(:\d+)?\//.test(api + '/')) {
    console.error('These scripts run only against a local system (localhost). Synthetic data only.');
    process.exit(2);
  }
  return api;
}

export function required(names) {
  const out = {};
  for (const k of names) {
    const v = env(k);
    if (!v) { console.error(`Missing ${k}. See the comment at the top of the script.`); process.exit(2); }
    out[k] = v;
  }
  return out;
}

export function client(api, store) {
  let token = '';
  const headers = (extra = {}) => ({ 'Content-Type': 'application/json', 'X-Tenant-Slug': store, ...(token ? { Authorization: `Bearer ${token}` } : {}), ...extra });
  async function call(method, path, body, extra = {}) {
    const res = await fetch(api + path, { method, headers: headers(extra), body: body === undefined ? undefined : JSON.stringify(body) });
    const text = await res.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { data = text; }
    return { status: res.status, data, bytes: text.length };
  }
  // W7-0: { exit: false } returns { failed: status } instead of stopping the script (smoke check).
  async function signIn(email, password, { exit = true } = {}) {
    const r = await call('POST', '/Auth/login', { email, password, tenantSlug: store });
    if (r.status !== 200 || !r.data?.token) {
      if (!exit) return { failed: r.status };
      console.error(`Sign-in failed (HTTP ${r.status}).`); process.exit(1);
    }
    token = r.data.token;
    return r.data;
  }
  return { call, signIn };
}

export function stats(list) {
  const s = [...list].sort((a, b) => a - b);
  const pick = (p) => (s.length ? s[Math.min(Math.max(Math.ceil((p / 100) * s.length), 1), s.length) - 1] : null);
  return { count: s.length, p50Ms: s.length ? Math.round(pick(50)) : null, p95Ms: s.length ? Math.round(pick(95)) : null, maxMs: s.length ? Math.round(s[s.length - 1]) : null };
}

export const iso = (d) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
