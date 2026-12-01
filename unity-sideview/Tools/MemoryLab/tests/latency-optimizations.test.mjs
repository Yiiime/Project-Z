import test from "node:test";
import assert from "node:assert/strict";
import { once } from "node:events";
import { readFileSync } from "node:fs";
import { createServer } from "../server.mjs";
import { SpeechService } from "../lib/speech.mjs";
import { extractReadyDialogue } from "../lib/actor-runtime.mjs";

const voices = JSON.parse(readFileSync(new URL("../tts-voices.json", import.meta.url)));
const config = () => ({ enabled: true, apiKey: "fixture-secret", voices });
const audio = Buffer.from([0, 0, 0, 16, 0, 240, 0, 0]);
function sse() {
  const text =
    "event: 352\r\ndata: " +
    JSON.stringify({ code: 0, data: audio.toString("base64") }) +
    '\r\n\r\nevent: 152\ndata: {"code":20000000,"message":"合成结束"}\n\n';
  return new Response(text, { headers: { "content-type": "text/event-stream" } });
}

test("extractReadyDialogue detects completed dialogue+delivery from partial JSON before action/info finish", () => {
  assert.equal(extractReadyDialogue('{"delivery":"轻快地说","dialogue":"你好'), null);
  assert.deepEqual(
    extractReadyDialogue('{"delivery":"轻快地说","dialogue":"你好呀！","action":{"opt'),
    { dialogue: "你好呀！", delivery: "轻快地说" },
  );
  assert.deepEqual(
    extractReadyDialogue('{"dialogue":"没问题。","action":{"option_id":"wait_here"}'),
    { dialogue: "没问题。", delivery: "" },
  );
});

test("prefetchSpeech starts streaming TTS early and adopts the exact in-flight attempt without a second upstream call", async (t) => {
  let ttsCalls = 0;
  const speech = new SpeechService({
    config,
    fetch: async () => {
      ttsCalls++;
      return sse();
    },
  });
  const provider = {
    mode: "simulated-stream-test",
    config: { topK: 6 },
    publicConfig: () => ({ configured: true }),
    request: (messages, options) => ({ messages, ...options }),
    call: async (req, { onDelta } = {}) => {
      assert.equal(req.stream, true);
      const ctx = JSON.parse(req.messages.at(-1).content);
      const waitId = ctx.available_actions.find((a) => a.type === "wait").id;
      const full = JSON.stringify({
        delivery: "平静温和地打招呼。",
        dialogue: "今天海风正好。",
        expression: "neutral",
        action: { option_id: waitId },
        info: { emotion: "relaxed", changes: {} },
      });
      const cut = full.indexOf('"expression"');
      onDelta?.(full.slice(0, cut));
      // Prefetch should already have triggered before trailing fields complete.
      assert.equal(ttsCalls, 1);
      onDelta?.(full.slice(cut));
      return { text: full, finishReason: "stop" };
    },
  };
  const app = createServer({
    dbPath: ":memory:",
    speech,
    backgroundEnabled: false,
    providerFactory: () => provider,
  });
  app.server.listen(0, "127.0.0.1");
  await once(app.server, "listening");
  const base = "http://127.0.0.1:" + app.server.address().port;
  t.after(async () => {
    speech.cancel();
    app.server.close();
    app.server.closeAllConnections();
    await once(app.server, "close");
    app.store.close();
  });
  const post = async (route, body) =>
    (
      await fetch(base + "/api/game/" + route, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Z-Memory": "1" },
        body: JSON.stringify(body),
      })
    ).json();
  const scope = { worldId: "early-tts", runId: "r1", day: 1, period: 0 };
  await post("open", scope);
  await post("focus", { ...scope, actorId: "z" });
  const ev = {
    id: "p1",
    seq: 1,
    kind: "utterance",
    day: 1,
    period: 0,
    speakerId: "player",
    recipientId: "z",
    conversationId: "c1",
    channel: "private_player_chat",
    text: "你好",
    locationId: "main_street",
  };
  await post("sync", { ...scope, eventData: ev });
  const utt = await post("utterance", {
    ...scope,
    actorId: "z",
    recipientId: "player",
    conversationId: "c1",
    channel: "private_player_chat",
    scene: "Street",
    locationId: "main_street",
    prefetchSpeech: true,
  });
  assert.equal(utt.ok, true, utt.error);
  await post("sync", {
    ...scope,
    eventData: {
      ...ev,
      id: "n1",
      seq: 2,
      speakerId: "z",
      recipientId: "player",
      text: utt.text,
      proposalId: utt.proposalId,
    },
  });
  const sp = await post("speech", {
    ...scope,
    actorId: "z",
    conversationId: "c1",
    proposalId: utt.proposalId,
  });
  assert.equal(sp.ok, true, sp.error);
  // Adopted the single early prefetch stream; never fired a duplicate paid TTS request.
  assert.equal(ttsCalls, 1);
  assert.ok(app.catalog.compactPrompt("z").length < app.catalog.prompt("z").length * 0.5);
});
