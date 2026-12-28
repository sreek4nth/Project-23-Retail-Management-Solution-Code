// W7-2 (review Finding A): positive and negative regression for the release smoke acceptance rules.
// Run: node --test scripts/cutover/   (CI runs it in the frontend job). No server, no network: fetch is a stub.
import test from 'node:test';
import assert from 'node:assert/strict';
import { planFromEnv, runSmoke, compareShops, parseShops, overall, RESULT } from './smoke-core.mjs';

const SHA = '5493477e1671eb796f6d5a986057424c8e6d245f';
const USERS = {
  'owner@x': { role: 'BoutiqueOwner', scope: { allShops: true, shops: [{ code: 'C1' }, { code: 'C2' }, { code: 'S3' }] }, staff: 200 },
  'manager@x': { role: 'StoreManager', scope: { allShops: false, shops: [{ code: 'C1' }] }, staff: 403 },
  'cashier@x': { role: 'Cashier', scope: { allShops: false, shops: [{ code: 'C1' }] }, staff: 403 },
};

// A stub of the server. `over` changes one behaviour for a negative case.
function server(over = {}) {
  const users = structuredClone(USERS);
  Object.assign(users, over.users ?? {});
  return async (url, init) => {
    const path = new URL(url).pathname;
    const token = (init.headers.Authorization ?? '').replace('Bearer ', '');
    const json = (status, body) => ({ status, json: async () => body });
    if (path === '/health/ready') return over.ready ?? json(200, { status: 'ready', database: 'connected' });
    if (path === '/api/Auth/login') {
      const { email, password } = JSON.parse(init.body);
      const u = users[email];
      if (!u || password !== 'pw') return json(401, { error: 'no' });
      return json(200, { token: `t:${email}`, role: u.role });
    }
    const u = users[token.replace('t:', '')];
    if (!u) return json(401, {});
    if (path === '/api/system/build') return json(200, { revision: over.revision ?? SHA, environment: 'Production' });
    if (path === '/api/organization/my-scope') return json(200, u.scope);
    if (path === '/api/organization/staff/accounts') return json(u.staff, u.staff === 200 ? [] : { error: 'no' });
    return json(404, {});
  };
}

const fullEnv = (extra = {}) => ({
  P23_STORE: 'c4', P23_EXPECT_SHA: SHA, P23_SHOP_INVENTORY: 'C1,C2,S3',
  P23_OWNER_EMAIL: 'owner@x', P23_OWNER_PASSWORD: 'pw', P23_OWNER_SHOPS: 'ALL',
  P23_MANAGER_EMAIL: 'manager@x', P23_MANAGER_PASSWORD: 'pw', P23_MANAGER_SHOPS: 'C1',
  P23_CASHIER_EMAIL: 'cashier@x', P23_CASHIER_PASSWORD: 'pw', P23_CASHIER_SHOPS: 'c1',
  ...extra,
});
const run = (env, over) => runSmoke({ root: 'http://localhost:5210', plan: planFromEnv(env), fetchImpl: server(over) });
const byId = (r, id) => r.checks.find((c) => c.id === id);

test('every mandatory check passes: release PASS, 14 mandatory checks', async () => {
  const r = await run(fullEnv());
  assert.equal(r.result, RESULT.PASS);
  assert.equal(r.checks.filter((c) => c.mandatory).length, 14);
  assert.ok(r.checks.every((c) => c.result === 'PASS'));
});

test('no expected release SHA: not a PASS (INCOMPLETE), build NOT_RUN', async () => {
  const env = fullEnv(); delete env.P23_EXPECT_SHA;
  const r = await run(env);
  assert.equal(r.result, RESULT.INCOMPLETE);
  assert.equal(byId(r, 'build').result, 'NOT_RUN');
});

test('a short SHA is not accepted as the release commit', async () => {
  const r = await run(fullEnv({ P23_EXPECT_SHA: '5493477' }));
  assert.equal(r.result, RESULT.INCOMPLETE);
  assert.match(byId(r, 'build').detail, /full 40-character/);
});

test('a different running build is a FAIL', async () => {
  const r = await run(fullEnv(), { revision: 'f'.repeat(40) });
  assert.equal(r.result, RESULT.FAIL);
  assert.equal(byId(r, 'build').result, 'FAIL');
});

test('a required role without credentials refuses the PASS (INCOMPLETE), not silently skipped', async () => {
  const env = fullEnv(); delete env.P23_CASHIER_EMAIL; delete env.P23_CASHIER_PASSWORD;
  const r = await run(env);
  assert.equal(r.result, RESULT.INCOMPLETE);
  for (const id of ['cashier.signin', 'cashier.role', 'cashier.shops', 'cashier.denied']) assert.equal(byId(r, id).result, 'NOT_RUN');
});

test('a role that is not required is an optional diagnostic and does not change the result', async () => {
  const env = fullEnv({ P23_REQUIRED_ROLES: 'OWNER,MANAGER', P23_OMIT_ROLES: 'CASHIER' }); delete env.P23_CASHIER_PASSWORD;
  const r = await run(env);
  assert.equal(r.result, RESULT.PASS);
  assert.equal(byId(r, 'cashier.signin').mandatory, false);
});

test('no approved shop scope for a role: NOT_VERIFIED, so INCOMPLETE', async () => {
  const env = fullEnv(); delete env.P23_MANAGER_SHOPS;
  const r = await run(env);
  assert.equal(byId(r, 'manager.shops').result, 'NOT_VERIFIED');
  assert.equal(r.result, RESULT.INCOMPLETE);
});

test('a manager who sees one shop more than approved is a FAIL', async () => {
  const r = await run(fullEnv(), { users: { 'manager@x': { ...USERS['manager@x'], scope: { allShops: false, shops: [{ code: 'C1' }, { code: 'C2' }] } } } });
  assert.equal(byId(r, 'manager.shops').result, 'FAIL');
  assert.equal(r.result, RESULT.FAIL);
});

test('a cashier who sees all shops is a FAIL even if C1 is among them', async () => {
  const r = await run(fullEnv(), { users: { 'cashier@x': { ...USERS['cashier@x'], scope: { allShops: true, shops: [{ code: 'C1' }] } } } });
  assert.equal(byId(r, 'cashier.shops').result, 'FAIL');
});

test('a wrong role, an allowed owner-only list for a manager, a failed sign-in are FAILs', async () => {
  const r1 = await run(fullEnv(), { users: { 'cashier@x': { ...USERS['cashier@x'], role: 'StoreManager' } } });
  assert.equal(byId(r1, 'cashier.role').result, 'FAIL');
  const r2 = await run(fullEnv(), { users: { 'manager@x': { ...USERS['manager@x'], staff: 200 } } });
  assert.equal(byId(r2, 'manager.denied').result, 'FAIL');
  const r3 = await run(fullEnv({ P23_OWNER_PASSWORD: 'wrong' }));
  assert.equal(byId(r3, 'owner.signin').result, 'FAIL');
  assert.equal(byId(r3, 'owner.shops').result, 'NOT_RUN');
  assert.equal(r3.result, RESULT.FAIL);
});

test('database not connected is a FAIL (the 28 Dec rehearsal case)', async () => {
  const r = await run(fullEnv(), { ready: { status: 503, json: async () => ({ status: 'degraded', database: 'disconnected' }) } });
  assert.equal(byId(r, 'ready').result, 'FAIL');
  assert.equal(r.result, RESULT.FAIL);
});

test('rules: shop comparison, parsing and the overall result', () => {
  assert.deepEqual(parseShops(' c1, C1 ,s3'), { all: false, codes: ['C1', 'S3'] });
  assert.equal(parseShops(''), null);
  assert.equal(compareShops({ all: false, codes: ['C1'] }, { allShops: false, shops: [] }).result, 'FAIL');
  assert.equal(compareShops({ all: true, codes: [] }, { allShops: false, shops: [{ code: 'C1' }] }).result, 'FAIL');
  assert.equal(overall([]), RESULT.INCOMPLETE);
  assert.equal(overall([{ mandatory: true, result: 'CHECK' }]), RESULT.INCOMPLETE);
  assert.equal(overall([{ mandatory: false, result: 'FAIL' }, { mandatory: true, result: 'PASS' }]), RESULT.PASS);
});

// W7-3 (review of the W7 corrections, GAP-W7-001 residual): role list bound to the release roles; ALL reconciled.
test('W7-3: an empty or separator-only required-role list is a configuration FAIL', async () => {
  for (const value of [',', ' , ,', ';']) {
    const r = await run(fullEnv({ P23_REQUIRED_ROLES: value }));
    assert.equal(r.result, RESULT.FAIL, `value "${value}"`);
    assert.ok(r.checks.some((c) => c.id.startsWith('config') && c.mandatory && c.result === 'FAIL'), `value "${value}"`);
  }
  const plan = planFromEnv(fullEnv({ P23_REQUIRED_ROLES: ',' }));
  assert.match(plan.configErrors.join(' | '), /no role in it/);
});

test('W7-3: a release role left out without an explicit omission is a FAIL (no accidental omission)', async () => {
  const r = await run(fullEnv({ P23_REQUIRED_ROLES: 'OWNER,MANAGER' }));
  assert.equal(r.result, RESULT.FAIL);
  assert.match(r.checks.filter((c) => c.id === 'config').map((c) => c.detail).join(' | '), /CASHIER is not required and not explicitly omitted/);
});

test('W7-3: OWNER can never be omitted; a role both required and omitted is a FAIL', async () => {
  const r1 = await run(fullEnv({ P23_OMIT_ROLES: 'OWNER' }));
  assert.equal(r1.result, RESULT.FAIL);
  assert.match(r1.checks.filter((c) => c.id === 'config').map((c) => c.detail).join(' | '), /OWNER is always required/);
  const r2 = await run(fullEnv({ P23_REQUIRED_ROLES: 'OWNER,MANAGER,CASHIER', P23_OMIT_ROLES: 'CASHIER' }));
  assert.equal(r2.result, RESULT.FAIL);
});

test('W7-3: the default (no P23_REQUIRED_ROLES) requires all three release roles; an explicit omission is honoured', async () => {
  const p = planFromEnv(fullEnv());
  assert.deepEqual(p.roles.filter((r) => r.required).map((r) => r.key), ['OWNER', 'MANAGER', 'CASHIER']);
  assert.deepEqual(p.configErrors, []);
  const env = fullEnv({ P23_OMIT_ROLES: 'MANAGER' }); delete env.P23_MANAGER_EMAIL; delete env.P23_MANAGER_PASSWORD;
  const r = await run(env);
  assert.equal(r.result, RESULT.PASS);
  assert.equal(r.checks.filter((c) => c.mandatory).length, 10);
});

test('W7-3: ALL is reconciled with the approved shop inventory', async () => {
  const noInv = fullEnv(); delete noInv.P23_SHOP_INVENTORY;
  const r1 = await run(noInv);
  assert.equal(byId(r1, 'owner.shops').result, 'NOT_VERIFIED');
  assert.equal(r1.result, RESULT.INCOMPLETE);
  const r2 = await run(fullEnv({ P23_SHOP_INVENTORY: 'C1,C2' }));
  assert.equal(byId(r2, 'owner.shops').result, 'FAIL');
  assert.equal(r2.result, RESULT.FAIL);
  const r3 = await run(fullEnv(), { users: { 'owner@x': { ...USERS['owner@x'], scope: { allShops: true, shops: [{ code: 'C1' }, { code: 'C2' }, { code: 'S3' }, { code: 'X9' }] } } } });
  assert.equal(byId(r3, 'owner.shops').result, 'FAIL');
});
