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
  P23_STORE: 'c4', P23_EXPECT_SHA: SHA,
  P23_OWNER_EMAIL: 'owner@x', P23_OWNER_PASSWORD: 'pw', P23_OWNER_SHOPS: 'ALL',
  P23_MANAGER_EMAIL: 'manager@x', P23_MANAGER_PASSWORD: 'pw', P23_MANAGER_SHOPS: 'C1',
  P23_CASHIER_EMAIL: 'cashier@x', P23_CASHIER_PASSWORD: 'pw', P23_CASHIER_SHOPS: 'c1',
  ...extra,
});
const run = (env, over) => runSmoke({ root: 'http://localhost:5210', plan: planFromEnv(env), fetchImpl: server(over) });
const byId = (r, id) => r.checks.find((c) => c.id === id);

test.only_dbg = 1;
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
  const env = fullEnv({ P23_REQUIRED_ROLES: 'OWNER,MANAGER' }); delete env.P23_CASHIER_PASSWORD;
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
