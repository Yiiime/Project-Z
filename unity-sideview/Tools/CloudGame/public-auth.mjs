import {randomBytes} from 'node:crypto';
import {body, digest, equal, json} from '../LanPlay/protocol.mjs';

const opaque = () => randomBytes(32).toString('base64url');
const validOpaque = value => typeof value === 'string' && /^[A-Za-z0-9_-]{43}$/.test(value);
const minute = 60_000;
const sessionTTL = 7 * 24 * 60 * minute;
const cookieName = 'pz_guest';

function fail(status, reason) {
  return Object.assign(new Error(reason), {status, reason});
}

function readCookie(req, name) {
  const entry = (req.headers.cookie || '')
    .split(';')
    .map(part => part.trim())
    .find(part => part.startsWith(name + '='));
  return entry?.slice(name.length + 1);
}

function setGuestCookie(res, token, maxAgeSeconds, cookiePath = '/z/') {
  res.setHeader(
    'Set-Cookie',
    `${cookieName}=${token}; Path=${cookiePath}; Secure; HttpOnly; SameSite=Lax; Max-Age=${maxAgeSeconds}`,
  );
}

export function createPublicAuth({db, readConfig}) {
  db.exec(`
    CREATE TABLE IF NOT EXISTS public_sessions (
      session_id TEXT PRIMARY KEY,
      guest_id TEXT NOT NULL,
      token_hash TEXT UNIQUE NOT NULL,
      created_at INTEGER NOT NULL,
      expires_at INTEGER NOT NULL,
      last_seen_at INTEGER NOT NULL
    );
    CREATE INDEX IF NOT EXISTS public_sessions_expires ON public_sessions(expires_at);
  `);

  const attempts = new Map();

  function checkOrigin(req, cfg, required = false) {
    const allowed = new Set(cfg.allowedOrigins || ['https://litingyi.com']);
    const origin = req.headers.origin;
    if (!origin) {
      if (required) throw fail(403, 'origin_required');
      return;
    }
    if (!allowed.has(origin)) throw fail(403, 'forbidden_origin');
  }

  function guest(req) {
    const token = readCookie(req, cookieName);
    if (!validOpaque(token)) return null;
    const now = Date.now();
    const row = db
      .prepare('SELECT session_id, guest_id FROM public_sessions WHERE token_hash=? AND expires_at>?')
      .get(digest(token), now);
    if (!row) return null;
    db.prepare('UPDATE public_sessions SET last_seen_at=? WHERE session_id=?').run(now, row.session_id);
    return {id: row.guest_id, sessionId: row.session_id};
  }

  function isActive(identity) {
    if (!identity?.sessionId || !identity?.id) return false;
    return !!db
      .prepare('SELECT 1 FROM public_sessions WHERE session_id=? AND guest_id=? AND expires_at>?')
      .get(identity.sessionId, identity.id, Date.now());
  }

  async function enter(req, res, cfg) {
    if (!cfg.enabled) throw fail(503, 'public_playtest_paused');
    checkOrigin(req, cfg, true);
    const type = (req.headers['content-type'] || '').split(';')[0].trim().toLowerCase();
    if (type !== 'application/json') throw fail(415, 'json_required');

    const now = Date.now();
    for (const [ip, item] of attempts) if (item.until <= now) attempts.delete(ip);
    const source = req.headers['x-real-ip'] || req.socket.remoteAddress || 'unknown';
    const bucket = attempts.get(source) || {count: 0, until: now + minute};
    attempts.set(source, bucket);
    if (++bucket.count > (cfg.enterPerMinutePerIp || 10)) throw fail(429, 'too_many_attempts');

    const bytes = await body(req, 1024);
    let payload;
    try { payload = JSON.parse(bytes.toString('utf8')); } catch { throw fail(400, 'invalid_json'); }
    const supplied = typeof payload?.passcode === 'string' ? payload.passcode.trim() : '';
    const passcodes = Array.isArray(cfg.passcodes) ? cfg.passcodes.filter(p => typeof p === 'string' && p.length >= 4) : [];
    if (!passcodes.length) throw fail(503, 'passcode_not_configured');

    let matched = false;
    for (const expected of passcodes) {
      if (supplied.length === expected.length && equal(supplied, expected)) matched = true;
    }
    if (!matched) throw fail(403, 'invalid_passcode');

    // Reuse existing valid cookie for the same browser so refreshes keep the same guest save.
    const existing = guest(req);
    if (existing) {
      return json(res, 200, {ok: true, guestId: existing.id, resumed: true});
    }

    db.prepare('DELETE FROM public_sessions WHERE expires_at<=?').run(now);
    const sessionId = opaque();
    const token = opaque();
    const guestId = 'guest_' + randomBytes(8).toString('hex');
    db.prepare('INSERT INTO public_sessions VALUES(?,?,?,?,?,?)').run(
      sessionId, guestId, digest(token), now, now + sessionTTL, now,
    );
    setGuestCookie(res, token, Math.floor(sessionTTL / 1000), cfg.cookiePath || '/z/');
    json(res, 200, {ok: true, guestId, resumed: false});
  }

  function logout(req, res, cfg) {
    checkOrigin(req, cfg, true);
    const current = guest(req);
    if (current) {
      db.prepare('DELETE FROM public_sessions WHERE session_id=?').run(current.sessionId);
    }
    setGuestCookie(res, '', 0, cfg.cookiePath || '/z/');
    json(res, 200, {ok: true});
  }

  async function handle(req, res, pathname, getCapacityInfo) {
    if (!pathname.startsWith('/public/')) return false;
    const cfg = readConfig();
    if (pathname === '/public/health' && req.method === 'GET') {
      const cap = typeof getCapacityInfo === 'function' ? getCapacityInfo() : {};
      json(res, 200, {ok: true, enabled: Boolean(cfg.enabled), ...cap});
      return true;
    }
    if (pathname === '/public/session' && req.method === 'GET') {
      checkOrigin(req, cfg, false);
      if (!cfg.enabled) throw fail(503, 'public_playtest_paused');
      const current = guest(req);
      if (!current) return json(res, 401, {ok: false, error: 'passcode_required'});
      json(res, 200, {ok: true, guestId: current.id});
      return true;
    }
    if (pathname === '/public/enter' && req.method === 'POST') {
      await enter(req, res, cfg);
      return true;
    }
    if (pathname === '/public/logout' && req.method === 'POST') {
      logout(req, res, cfg);
      return true;
    }
    json(res, 405, {error: 'method_not_allowed'});
    return true;
  }

  return {handle, guest, isActive, checkOrigin};
}
