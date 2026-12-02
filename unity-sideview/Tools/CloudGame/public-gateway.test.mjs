import assert from 'node:assert/strict';
import {randomBytes} from 'node:crypto';
import test from 'node:test';
import {DatabaseSync} from 'node:sqlite';
import {createPublicServer} from './public-server.mjs';
import {PublicGameBudget} from './public-budget.mjs';

async function startTestServer(configOverride = {}) {
  const db = new DatabaseSync(':memory:');
  const cfg = {
    enabled: true,
    passcodes: ['MOON2026'],
    maxActiveGuests: 2,
    enterPerMinutePerIp: 5,
    allowedOrigins: ['https://litingyi.com'],
    cookiePath: '/z/',
    ...configOverride,
  };
  const server = createPublicServer({
    db,
    readConfig: () => cfg,
    host: {
      serverUrl: 'https://127.0.0.1:49461/',
      invitation: 'a'.repeat(64),
      certificate: '-----BEGIN CERTIFICATE-----\nFAKE\n-----END CERTIFICATE-----',
    },
    identityKey: randomBytes(32),
  });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const {port} = server.address();
  return {
    baseUrl: `http://127.0.0.1:${port}`,
    close: () => new Promise(resolve => server.close(() => { db.close(); resolve(); })),
  };
}

test('public passcode enter issues HttpOnly cookie, resumes session, rejects invalid passcode and bad origin', async () => {
  const srv = await startTestServer();
  try {
    // Health endpoint
    const health = await fetch(srv.baseUrl + '/public/health');
    assert.equal(health.status, 200);
    const healthJson = await health.json();
    assert.equal(healthJson.ok, true);
    assert.equal(healthJson.maxActiveGuests, 2);

    // Without cookie, session requires passcode
    const noAuth = await fetch(srv.baseUrl + '/public/session');
    assert.equal(noAuth.status, 401);

    // Cross-origin enter must be blocked (CSRF protection)
    const badOrigin = await fetch(srv.baseUrl + '/public/enter', {
      method: 'POST',
      headers: {'content-type': 'application/json', origin: 'https://evil.example'},
      body: JSON.stringify({passcode: 'MOON2026'}),
    });
    assert.equal(badOrigin.status, 403);

    // Wrong passcode rejected
    const wrong = await fetch(srv.baseUrl + '/public/enter', {
      method: 'POST',
      headers: {'content-type': 'application/json', origin: 'https://litingyi.com'},
      body: JSON.stringify({passcode: 'WRONG123'}),
    });
    assert.equal(wrong.status, 403);

    // Valid passcode issues cookie
    const ok = await fetch(srv.baseUrl + '/public/enter', {
      method: 'POST',
      headers: {'content-type': 'application/json', origin: 'https://litingyi.com'},
      body: JSON.stringify({passcode: 'MOON2026'}),
    });
    assert.equal(ok.status, 200);
    const cookieHeader = ok.headers.get('set-cookie') || '';
    assert.match(cookieHeader, /pz_guest=[A-Za-z0-9_-]{43}/);
    assert.match(cookieHeader, /HttpOnly/);
    assert.match(cookieHeader, /Path=\/z\//);
    const cookiePair = cookieHeader.split(';')[0];
    const enterBody = await ok.json();
    assert.match(enterBody.guestId, /^guest_[a-f0-9]{16}$/);

    // Session endpoint recognizes issued cookie
    const sess = await fetch(srv.baseUrl + '/public/session', {
      headers: {cookie: cookiePair, origin: 'https://litingyi.com'},
    });
    assert.equal(sess.status, 200);
    const sessBody = await sess.json();
    assert.equal(sessBody.guestId, enterBody.guestId);

    // Logout revokes session
    const logout = await fetch(srv.baseUrl + '/public/logout', {
      method: 'POST',
      headers: {cookie: cookiePair, origin: 'https://litingyi.com'},
    });
    assert.equal(logout.status, 200);

    const afterLogout = await fetch(srv.baseUrl + '/public/session', {
      headers: {cookie: cookiePair},
    });
    assert.equal(afterLogout.status, 401);
  } finally {
    await srv.close();
  }
});

test('PublicGameBudget enforces concurrent active guest cap and daily generation quota', () => {
  const db = new DatabaseSync(':memory:');
  try {
    const budget = new PublicGameBudget(db, {
      maxActiveGuests: 2,
      limits: {generationRequests: [2, 3], speechRequests: [1, 2], asrSeconds: [0, 0], liveSeconds: [60, 120], rooms: [1, 2]},
    });

    const r1 = budget.enter('guest_1');
    const r2 = budget.enter('guest_2');
    // Third distinct guest rejected when cap=2
    assert.throws(() => budget.enter('guest_3'), err => err.status === 503 && err.message === 'public_capacity_full');
    r1();
    r2();

    // Per-guest daily quota enforced
    budget.charge('guest_1', {generationRequests: 1});
    budget.charge('guest_1', {generationRequests: 1});
    assert.throws(() => budget.charge('guest_1', {generationRequests: 1}), err => err.status === 429);

    // Global pool daily quota enforced (2 used by guest_1, 1 more allowed for guest_2, then blocked)
    budget.charge('guest_2', {generationRequests: 1});
    assert.throws(() => budget.charge('guest_2', {generationRequests: 1}), err => err.status === 429);
  } finally {
    db.close();
  }
});
