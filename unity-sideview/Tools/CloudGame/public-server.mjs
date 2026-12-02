import {createHmac} from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import https from 'node:https';
import path from 'node:path';
import {DatabaseSync} from 'node:sqlite';
import {allowed, body, json, proxy} from '../LanPlay/protocol.mjs';
import {createPublicAuth} from './public-auth.mjs';
import {PublicGameBudget} from './public-budget.mjs';

const uuid = '[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}';
const livePath = new RegExp(
  '^/v1/live/sessions/(' + uuid + ')(?:/(events|inputs|receipts|control|heartbeat|asr|dictation|voice/config|artifacts/[a-f0-9]{64}|audio-stream/' + uuid + '))?$',
);
const memoryWork = new Set(['sync', 'intent', 'utterance', 'story/plan', 'daily/pulse', 'phone/reply']);
const fail = (status, message) => Object.assign(new Error(message), {status});

function gameRoute(req) {
  const [pathname, query] = req.url.split('?');
  const match = /^\/(memory|live)(\/[A-Za-z0-9/-]+)$/.exec(pathname);
  if (!match || !allowed(match[1], req.method, match[2])) return null;
  const [, surface, routePath] = match;
  let room, operation;
  if (surface === 'live' && routePath !== '/health' && routePath !== '/v1/live/sessions') {
    const parts = livePath.exec(routePath);
    if (!parts) return null;
    [, room, operation] = parts;
  }
  if (query !== undefined && !(operation === 'events' && req.method === 'GET' && /^afterSeq=\d{1,15}$/.test(query))) {
    return null;
  }
  return {surface, path: routePath, room, operation};
}

function admission(route, method, envelope) {
  const counts = {};
  let roomToRenew;
  if (method === 'POST') {
    if (route.surface === 'memory') {
      const action = route.path.slice('/api/game/'.length);
      if (memoryWork.has(action)) counts.generationRequests = 1;
      if (action === 'speech' || action === 'speech/stream') counts.speechRequests = 1;
    } else if (route.path === '/v1/live/sessions') {
      counts.rooms = 1;
      counts.generationRequests = 1;
    } else if (route.operation === 'heartbeat' || (route.operation === 'control' && envelope?.action === 'resume')) {
      roomToRenew = route.room;
      if (route.operation === 'control') counts.generationRequests = 1;
    } else if (route.operation === 'inputs' || (route.operation === 'control' && envelope?.action === 'retry_reply')) {
      counts.generationRequests = 1;
    }
  }
  return {counts, roomToRenew};
}

function registerGuest(url, invitation, certificate, identity) {
  return new Promise((resolve, reject) => {
    const registration = https.request(
      new URL('/register', url),
      {
        method: 'POST',
        ca: certificate,
        rejectUnauthorized: true,
        headers: {'content-type': 'application/json', authorization: 'Bearer ' + invitation},
        signal: AbortSignal.timeout(8000),
      },
      response => {
        response.resume();
        if (response.statusCode === 200) resolve();
        else reject(fail(response.statusCode === 429 ? 503 : 503, 'public_capacity_full'));
      },
    );
    registration.once('error', () => reject(fail(503, 'game_registration_unavailable')));
    registration.end(JSON.stringify(identity));
  });
}

export function createPublicServer({db, readConfig, host, identityKey, allowedHosts = new Set(['litingyi.com', '127.0.0.1', 'localhost'])}) {
  const privateOrigin = new URL(host.serverUrl);
  const auth = createPublicAuth({db, readConfig});
  const budgets = new PublicGameBudget(db);
  const registered = new Map();

  async function playerFor(guestId) {
    if (registered.has(guestId)) return registered.get(guestId);
    const derive = scope => createHmac('sha256', identityKey).update('project-z/public/' + scope + '/' + guestId).digest('hex');
    const identity = {id: derive('player-id').slice(0, 32), secret: derive('player-secret')};
    const pending = registerGuest(privateOrigin, host.invitation, host.certificate, identity).then(() => identity.secret);
    registered.set(guestId, pending);
    try { return await pending; }
    catch (error) { registered.delete(guestId); throw error; }
  }

  return http.createServer({maxHeaderSize: 16384}, async (req, res) => {
    try {
      res.setHeader('Cache-Control', 'no-store');
      res.setHeader('X-Content-Type-Options', 'nosniff');
      res.setHeader('Referrer-Policy', 'same-origin');

      const hostHeader = (req.headers.host || '').split(':')[0].toLowerCase();
      if (!allowedHosts.has(hostHeader)) return json(res, 421, {error: 'invalid_host'});

      const raw = req.url || '/';
      const mark = raw.indexOf('?');
      const pathname = mark < 0 ? raw : raw.slice(0, mark);
      if (!/^\/[A-Za-z0-9/-]+$/.test(pathname) || pathname.includes('//') || raw.length > 4096 || raw.includes('#')) {
        return json(res, 404, {error: 'not_found'});
      }

      const cfg = readConfig();
      if (pathname.startsWith('/public/')) {
        await auth.handle(req, res, pathname, () => budgets.capacityInfo(cfg.maxActiveGuests));
        return;
      }

      if (!['GET', 'POST'].includes(req.method)) return json(res, 405, {error: 'method_not_allowed'});
      auth.checkOrigin(req, cfg, req.method === 'POST');
      if (!cfg.enabled) return json(res, 503, {error: 'public_playtest_paused'});

      const route = gameRoute(req);
      if (!route) return json(res, 404, {error: 'not_found'});
      if (route.operation === 'asr' || route.operation === 'dictation') {
        return json(res, 403, {error: 'microphone_disabled_in_web'});
      }

      const guest = auth.guest(req);
      if (!guest) return json(res, 401, {error: 'passcode_required'});

      const release = budgets.enter(guest.id, cfg.maxActiveGuests);
      let monitor;
      try {
        if (route.operation === 'voice/config') {
          return json(res, 200, {configured: false, requested: false});
        }
        let bytes, envelope;
        if (req.method === 'POST') {
          const type = (req.headers['content-type'] || '').split(';')[0].trim().toLowerCase();
          if (type !== 'application/json') throw fail(415, 'unsupported_content_type');
          bytes = await body(req, route.surface === 'live' ? 32768 : 2_000_000);
          try { envelope = JSON.parse(bytes); } catch { throw fail(400, 'invalid_json'); }
          if (!envelope || typeof envelope !== 'object' || Array.isArray(envelope)) throw fail(400, 'invalid_json');
        }
        const secret = await playerFor(guest.id);
        if (res.destroyed) return;
        if (!auth.isActive(guest)) return json(res, 401, {error: 'passcode_required'});
        const {counts, roomToRenew} = admission(route, req.method, envelope);
        budgets.charge(guest.id, counts, roomToRenew, cfg.limits);

        monitor = setInterval(() => {
          try { if (auth.isActive(guest)) return; } catch {}
          res.destroy();
        }, 5000);
        monitor.unref();

        const target = new URL(req.url, privateOrigin);
        await proxy(req, res, target, {bytes, ca: host.certificate, headers: {authorization: 'Bearer ' + secret}});
      } finally {
        clearInterval(monitor);
        release();
      }
    } catch (error) {
      if (res.headersSent) { res.destroy(); return; }
      const status = [400, 401, 403, 404, 405, 409, 413, 415, 421, 429, 503].includes(error.status) ? error.status : 503;
      const message = error.status === 413
        ? 'body_too_large'
        : error.status === status && /^[a-zA-Z0-9_]{1,64}$/.test(error.message)
          ? error.message
          : 'service_unavailable';
      console.warn('[public-web]', status, message, req.method, req.url?.split('?')[0]);
      json(res, status, {error: message});
    }
  });
}

// Standalone entry point when launched via systemd (`project-z-public-web.service`).
if (import.meta.url === `file://${process.argv[1]}`) {
  const credentials = process.env.CREDENTIALS_DIRECTORY;
  if (!credentials) throw Error('systemd_credentials_required');
  process.umask(0o077);
  const state = process.env.STATE_DIRECTORY || '/var/lib/project-z-cloud';
  const configFile = process.env.PUBLIC_ACCESS_CONFIG || '/etc/project-z-cloud/public-access.json';
  const port = Number(process.env.PUBLIC_GAME_PORT || 49520);
  const readCredential = name => fs.readFileSync(path.join(credentials, name));

  const db = new DatabaseSync(path.join(state, 'public-web.sqlite'));
  db.exec('PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA busy_timeout=3000;');

  function readConfig() {
    const raw = JSON.parse(fs.readFileSync(configFile, 'utf8'));
    if (!raw || typeof raw !== 'object') throw Error('invalid_public_config');
    let limits = null;
    if (raw.limits && typeof raw.limits === 'object' && !Array.isArray(raw.limits)) {
      const parsed = {};
      for (const [k, pair] of Object.entries(raw.limits)) {
        if (Array.isArray(pair) && pair.length === 2 && Number.isInteger(pair[0]) && Number.isInteger(pair[1]) && pair[0] >= 0 && pair[1] >= 0) {
          parsed[k] = pair;
        }
      }
      if (Object.keys(parsed).length) limits = parsed;
    }
    return {
      enabled: Boolean(raw.enabled),
      passcodes: Array.isArray(raw.passcodes) ? raw.passcodes : [],
      maxActiveGuests: Number.isInteger(raw.maxActiveGuests) && raw.maxActiveGuests > 0 ? raw.maxActiveGuests : 4,
      enterPerMinutePerIp: Number.isInteger(raw.enterPerMinutePerIp) ? raw.enterPerMinutePerIp : 10,
      allowedOrigins: Array.isArray(raw.allowedOrigins) && raw.allowedOrigins.length ? raw.allowedOrigins : ['https://litingyi.com'],
      cookiePath: typeof raw.cookiePath === 'string' && raw.cookiePath.startsWith('/') ? raw.cookiePath : '/z/',
      limits,
    };
  }
  readConfig(); // Fail closed on malformed config at startup.

  const host = JSON.parse(readCredential('game-host.json'));
  const identityKey = readCredential('identity-key');
  const server = createPublicServer({db, readConfig, host, identityKey});
  server.headersTimeout = 10000;
  server.requestTimeout = 30000;
  server.maxHeadersCount = 50;
  server.listen(port, '127.0.0.1', () => console.log(`Project Z public WebGL gateway listening on 127.0.0.1:${port}.`));
  for (const signal of ['SIGINT', 'SIGTERM']) {
    process.once(signal, () => {
      server.close(() => { db.close(); });
      server.closeAllConnections();
    });
  }
}
