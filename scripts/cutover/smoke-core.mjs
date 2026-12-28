// W7-2 (review of W7, Finding A - MANDATORY_GATE): release smoke acceptance.
// A release PASS needs every MANDATORY check to be PASS. A mandatory check that is missing, not run, not verified
// or failed refuses the release PASS. Optional diagnostics (roles that are not required) never change the result.
//
// Mandatory:  ready  - server ready and database connected
//             build  - the running build is exactly the expected release commit (40-hex SHA required)
//             for every required role: signin, role (exact), shops (exact match with the approved scope), denied
//             (owner-only staff list: owner 200, manager / cashier 403)
// Results:    PASS (all mandatory PASS) | FAIL (any mandatory FAIL) | INCOMPLETE (otherwise: something missing)
//
// Pure module: no environment, files or process exit here (see first-day-smoke.mjs); fetch is injected for tests.

export const RESULT = { PASS: 'PASS', FAIL: 'FAIL', INCOMPLETE: 'INCOMPLETE' };
const ROLE_DEFS = {
  OWNER: { expectRole: 'BoutiqueOwner', staffList: 200 },
  MANAGER: { expectRole: 'StoreManager', staffList: 403 },
  CASHIER: { expectRole: 'Cashier', staffList: 403 },
};
const SHA_RE = /^[0-9a-f]{40}$/;

/** Builds the run plan from environment-like values. Never throws; problems become NOT_RUN / NOT_VERIFIED checks. */
export function planFromEnv(env) {
  const get = (k) => (env[k] ?? '').toString().trim();
  const required = (get('P23_REQUIRED_ROLES') || 'OWNER,MANAGER,CASHIER')
    .split(',').map((r) => r.trim().toUpperCase()).filter(Boolean);
  const unknown = required.filter((r) => !ROLE_DEFS[r]);
  const roles = Object.keys(ROLE_DEFS).map((key) => ({
    key,
    required: required.includes(key),
    email: get(`P23_${key}_EMAIL`),
    password: get(`P23_${key}_PASSWORD`),
    expectShops: parseShops(get(`P23_${key}_SHOPS`)),
    ...ROLE_DEFS[key],
  })).filter((r) => r.required || r.email);
  return { store: get('P23_STORE'), expectSha: get('P23_EXPECT_SHA').toLowerCase(), roles, unknownRoles: unknown };
}

/** "ALL" -> { all: true }; "C1, s3" -> { codes: ['C1','S3'] }; empty -> null (not approved). */
export function parseShops(text) {
  if (!text) return null;
  if (text.toUpperCase() === 'ALL') return { all: true, codes: [] };
  const codes = [...new Set(text.split(',').map((c) => c.trim().toUpperCase()).filter(Boolean))].sort();
  return codes.length ? { all: false, codes } : null;
}

/** Compares the returned my-scope answer with the approved scope. Returns { result, detail }. */
export function compareShops(expect, scope) {
  const got = Array.isArray(scope?.shops) ? [...new Set(scope.shops.map((s) => String(s.code ?? '').toUpperCase()))].sort() : [];
  const gotText = scope?.allShops ? `all shops (${got.join(', ')})` : got.join(', ') || 'no shop';
  if (!expect) return { result: 'NOT_VERIFIED', detail: `got ${gotText}; no approved scope given (P23_<ROLE>_SHOPS)` };
  if (expect.all) return scope?.allShops === true
    ? { result: 'PASS', detail: gotText }
    : { result: 'FAIL', detail: `expected all shops, got ${gotText}` };
  if (scope?.allShops === true) return { result: 'FAIL', detail: `expected only ${expect.codes.join(', ')}, got ${gotText}` };
  const same = got.length === expect.codes.length && got.every((c, i) => c === expect.codes[i]);
  return same ? { result: 'PASS', detail: gotText } : { result: 'FAIL', detail: `expected ${expect.codes.join(', ')}, got ${gotText}` };
}

/** Overall release result from the checks (only mandatory ones count). */
export function overall(checks) {
  const mandatory = checks.filter((c) => c.mandatory);
  if (mandatory.length === 0) return RESULT.INCOMPLETE;
  if (mandatory.some((c) => c.result === 'FAIL')) return RESULT.FAIL;
  return mandatory.every((c) => c.result === 'PASS') ? RESULT.PASS : RESULT.INCOMPLETE;
}

/**
 * Runs the smoke against `root` (server root, e.g. http://localhost:5210) with the plan.
 * `fetchImpl` is the fetch function (global fetch in use, a stub in tests). Read-only: GET requests and sign-in only.
 */
export async function runSmoke({ root, plan, fetchImpl = fetch, log = () => {} }) {
  const checks = [];
  const add = (id, what, mandatory, result, detail = '') => {
    const c = { id, what, mandatory, result, detail };
    checks.push(c);
    log(c);
    return c;
  };
  const call = async (method, path, token, body) => {
    try {
      const r = await fetchImpl(root + path, {
        method,
        headers: {
          'Content-Type': 'application/json',
          'X-Tenant-Slug': plan.store,
          ...(token ? { Authorization: `Bearer ${token}` } : {}),
        },
        body: body ? JSON.stringify(body) : undefined,
      });
      let data = null;
      try { data = await r.json(); } catch { /* not JSON */ }
      return { status: r.status, data };
    } catch (e) {
      return { status: 0, data: null, error: e?.code ?? e?.message ?? 'no answer' };
    }
  };

  for (const r of plan.unknownRoles ?? []) add(`role.${r.toLowerCase()}`, `required role ${r} is known`, true, 'FAIL', 'unknown role name in P23_REQUIRED_ROLES');
  if (!plan.store) add('store', 'store ID given (P23_STORE)', true, 'NOT_RUN', 'P23_STORE not set');

  const ready = await call('GET', '/health/ready');
  add('ready', 'server ready, database connected', true,
    ready.status === 200 && ready.data?.database === 'connected' ? 'PASS' : 'FAIL',
    ready.status ? `HTTP ${ready.status}${ready.data?.database ? `, database ${ready.data.database}` : ''}` : `no answer (${ready.error})`);

  let buildToken = null;
  for (const role of plan.roles) {
    const tag = role.key.toLowerCase();
    const m = role.required;
    if (!role.email || !role.password) {
      const missing = [!role.email && `P23_${role.key}_EMAIL`, !role.password && `P23_${role.key}_PASSWORD`].filter(Boolean).join(', ');
      add(`${tag}.signin`, `${tag} sign-in`, m, 'NOT_RUN', `${missing} not set`);
      for (const [id, what] of [['role', `${tag} role is ${role.expectRole}`], ['shops', `${tag} shop scope = approved`], ['denied', `${tag}: staff list (owner only) -> ${role.staffList}`]])
        add(`${tag}.${id}`, what, m, 'NOT_RUN', 'no sign-in');
      continue;
    }
    const login = await call('POST', '/api/Auth/login', null, { email: role.email, password: role.password, tenantSlug: plan.store });
    const token = login.status === 200 ? login.data?.token : null;
    if (!token) {
      add(`${tag}.signin`, `${tag} sign-in`, m, 'FAIL', login.status ? `HTTP ${login.status}` : `no answer (${login.error})`);
      for (const [id, what] of [['role', `${tag} role is ${role.expectRole}`], ['shops', `${tag} shop scope = approved`], ['denied', `${tag}: staff list (owner only) -> ${role.staffList}`]])
        add(`${tag}.${id}`, what, m, 'NOT_RUN', 'sign-in failed');
      continue;
    }
    add(`${tag}.signin`, `${tag} sign-in`, m, 'PASS');
    add(`${tag}.role`, `${tag} role is ${role.expectRole}`, m, login.data?.role === role.expectRole ? 'PASS' : 'FAIL', `got ${login.data?.role ?? 'nothing'}`);
    buildToken = buildToken ?? token;

    const scope = await call('GET', '/api/organization/my-scope', token);
    if (scope.status !== 200) add(`${tag}.shops`, `${tag} shop scope = approved`, m, 'FAIL', `HTTP ${scope.status}`);
    else {
      const cmp = compareShops(role.expectShops, scope.data);
      add(`${tag}.shops`, `${tag} shop scope = approved`, m, cmp.result, cmp.detail);
    }

    const staff = await call('GET', '/api/organization/staff/accounts', token);
    add(`${tag}.denied`, `${tag}: staff list (owner only) -> ${role.staffList}`, m,
      staff.status === role.staffList ? 'PASS' : 'FAIL', `HTTP ${staff.status}`);
  }

  // The build is read after a successful sign-in (the endpoint is not anonymous).
  if (!SHA_RE.test(plan.expectSha ?? '')) {
    add('build', 'running build = release commit', true, 'NOT_RUN',
      plan.expectSha ? `P23_EXPECT_SHA "${plan.expectSha}" is not a full 40-character commit` : 'P23_EXPECT_SHA not set');
  } else if (!buildToken) {
    add('build', 'running build = release commit', true, 'NOT_RUN', 'no successful sign-in to read the build');
  } else {
    const b = await call('GET', '/api/system/build', buildToken);
    const rev = String(b.data?.revision ?? '');
    add('build', 'running build = release commit', true,
      b.status === 200 && rev === plan.expectSha ? 'PASS' : 'FAIL',
      b.status === 200 ? `running ${rev} (${b.data?.environment ?? '?'}), expected ${plan.expectSha}` : `HTTP ${b.status}`);
  }

  return { checks, result: overall(checks) };
}
