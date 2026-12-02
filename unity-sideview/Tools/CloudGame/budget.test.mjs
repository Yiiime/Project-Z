import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createCloudProviderFetch } from './provider-budget.mjs';

test('cloud provider budget supports sustained bridged live turns without tripping daily limit after ~50 calls', async () => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'z-cloud-budget-test-'));
  const prevId = process.env.Z_CLOUD_PLAYER_ID;
  const prevRoot = process.env.Z_LAN_HOST_ROOT;
  const prevFetch = globalThis.fetch;
  try {
    process.env.Z_CLOUD_PLAYER_ID = '1f2ad5cb411e08ada128ec866d30a17f';
    process.env.Z_LAN_HOST_ROOT = tmp;
    globalThis.fetch = async () => Response.json({ choices: [{ finish_reason: 'stop', message: { content: '{}' } }] });

    const guardedFetch = createCloudProviderFetch();
    // Simulate realistic bridged live Chinese prompt (~115 KB UTF-8 bytes) across 80 calls
    const chinesePayload = JSON.stringify({
      model: 'deepseek-flash',
      max_tokens: 1500,
      messages: [
        { role: 'system', content: '月亮岛直播间人设上下文。'.repeat(3200) },
        { role: 'user', content: '晚上好呀，今天海风很舒服。' },
      ],
    });
    assert(Buffer.byteLength(chinesePayload) > 100_000);

    for (let i = 0; i < 80; i++) {
      const res = await guardedFetch('https://api.deepseek.com/chat/completions', {
        method: 'POST',
        body: chinesePayload,
      });
      assert.equal(res.status, 200, `call #${i + 1} should succeed instead of tripping provider_daily_limit`);
    }
  } finally {
    globalThis.fetch = prevFetch;
    if (prevId === undefined) delete process.env.Z_CLOUD_PLAYER_ID; else process.env.Z_CLOUD_PLAYER_ID = prevId;
    if (prevRoot === undefined) delete process.env.Z_LAN_HOST_ROOT; else process.env.Z_LAN_HOST_ROOT = prevRoot;
    fs.rmSync(tmp, { recursive: true, force: true });
  }
});

test('cloud provider budget still enforces daily token limit against runaway usage', async () => {
  const { DatabaseSync } = await import('node:sqlite');
  const { GameBudget } = await import('./budget.mjs');
  const db = new DatabaseSync(':memory:');
  const budget = new GameBudget(db);
  budget.charge('m1', { providerTokenUnits: 23_999_000 });
  assert.throws(
    () => budget.charge('m1', { providerTokenUnits: 5_000 }),
    err => err.status === 429 && err.message === 'daily_providerTokenUnits_limit'
  );
  db.close();
});
