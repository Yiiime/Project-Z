// Independent daily budget and active-player concurrency guard for public WebGL playtesters.
// Keeps public traffic strictly isolated from internal team quotas and protects small host RAM.
const defaultLimits = {
  generationRequests: [300, 3000],
  speechRequests: [150, 1500],
  asrSeconds: [0, 0],
  liveSeconds: [3600, 28800],
  rooms: [20, 200],
};

function quotaError(message, status = 429) {
  return Object.assign(new Error(message), {status});
}

export class PublicGameBudget {
  constructor(db, options = {}) {
    this.db = db;
    this.limits = {...defaultLimits, ...(options.limits || {})};
    this.maxActiveGuests = options.maxActiveGuests ?? 4;
    this.activeGuestTtlMs = options.activeGuestTtlMs ?? 90_000;
    db.exec(`
      CREATE TABLE IF NOT EXISTS public_usage (
        day TEXT NOT NULL, kind TEXT NOT NULL, guest TEXT NOT NULL, units INTEGER NOT NULL,
        PRIMARY KEY(day, kind, guest)
      );
      CREATE TABLE IF NOT EXISTS public_live_leases (
        guest TEXT NOT NULL, room TEXT NOT NULL, end_second INTEGER NOT NULL,
        PRIMARY KEY(guest, room)
      );
    `);
    this.used = db.prepare(
      'SELECT COALESCE(SUM(units),0) AS total, COALESCE(SUM(CASE WHEN guest=? THEN units ELSE 0 END),0) AS own FROM public_usage WHERE day=? AND kind=?',
    );
    this.add = db.prepare(
      'INSERT INTO public_usage VALUES(?,?,?,?) ON CONFLICT(day,kind,guest) DO UPDATE SET units=units+excluded.units',
    );
    this.lease = db.prepare('SELECT end_second FROM public_live_leases WHERE guest=? AND room=?');
    this.setLease = db.prepare(
      'INSERT INTO public_live_leases VALUES(?,?,?) ON CONFLICT(guest,room) DO UPDATE SET end_second=excluded.end_second',
    );
    this.expireLeases = db.prepare('DELETE FROM public_live_leases WHERE end_second < ?');

    this.guests = new Map();
    this.recentActive = new Map(); // guestId -> lastActivityMs
    this.inFlight = 0;
    this.window = 0;
    this.requests = 0;
  }

  pruneActive(now = Date.now()) {
    for (const [id, seenAt] of this.recentActive) {
      if (now - seenAt > this.activeGuestTtlMs) this.recentActive.delete(id);
    }
  }

  capacityInfo(maxOverride) {
    this.pruneActive();
    return {
      activeGuests: this.recentActive.size,
      maxActiveGuests: maxOverride ?? this.maxActiveGuests,
    };
  }

  enter(guestId, maxActiveOverride) {
    const now = Date.now();
    const cap = maxActiveOverride ?? this.maxActiveGuests;
    this.pruneActive(now);
    if (!this.recentActive.has(guestId) && this.recentActive.size >= cap) {
      throw quotaError('public_capacity_full', 503);
    }
    this.recentActive.set(guestId, now);

    const minute = Math.floor(now / 60000);
    if (this.window !== minute) {
      this.window = minute;
      this.requests = 0;
      for (const [id, item] of this.guests) {
        if (!item.active) this.guests.delete(id);
        else item.count = 0;
      }
    }
    const item = this.guests.get(guestId) || {active: 0, count: 0};
    if (item.active >= 12 || this.inFlight >= 48 || item.count >= 300 || this.requests >= 1200) {
      throw quotaError('public_rate_limited', 429);
    }
    this.guests.set(guestId, item);
    item.active++;
    item.count++;
    this.inFlight++;
    this.requests++;
    return () => {
      item.active--;
      this.inFlight--;
      this.recentActive.set(guestId, Date.now());
    };
  }

  charge(guestId, counts, roomToRenew = null, limitsOverride = null) {
    if (!roomToRenew && !Object.keys(counts).length) return;
    const activeLimits = limitsOverride ? {...this.limits, ...limitsOverride} : this.limits;
    const date = new Date();
    const today = date.toISOString().slice(0, 10);
    const second = Math.floor(date.getTime() / 1000);
    this.db.exec('BEGIN IMMEDIATE');
    try {
      if (roomToRenew) {
        this.expireLeases.run(second);
        const oldEnd = this.lease.get(guestId, roomToRenew)?.end_second || second;
        counts.liveSeconds = Math.max(0, second + 30 - Math.max(oldEnd, second));
        this.setLease.run(guestId, roomToRenew, second + 30);
      }
      for (const [kind, amount] of Object.entries(counts)) {
        if (!Object.hasOwn(activeLimits, kind) || !Number.isSafeInteger(amount) || amount < 0) {
          throw new Error('invalid_public_quota_charge');
        }
        if (!amount) continue;
        const used = this.used.get(guestId, today, kind);
        const [perGuest, allGuests] = activeLimits[kind];
        if (used.own + amount > perGuest || used.total + amount > allGuests) {
          throw quotaError('public_daily_' + kind + '_limit', 429);
        }
        this.add.run(today, kind, guestId, amount);
      }
      this.db.exec('COMMIT');
    } catch (error) {
      this.db.exec('ROLLBACK');
      throw error;
    }
  }
}
