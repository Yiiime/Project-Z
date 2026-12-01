import test from "node:test";
import assert from "node:assert/strict";
import { once } from "node:events";
import { createServer } from "../server.mjs";
import { allowed } from "../../LanPlay/protocol.mjs";

async function startFixture(t, { providerCall, decide } = {}) {
  const app = createServer({
    dbPath: ":memory:",
    backgroundEnabled: false,
    decide,
    providerFactory: () => ({
      mode: "simulated",
      config: {},
      publicConfig: () => ({ configured: true }),
      request: (messages) => ({ messages }),
      call:
        providerCall ||
        (async (req) => {
          const payload = JSON.parse(req.messages[1].content);
          if (payload.roomPlace) {
            const [a, b] = payload.actors;
            return {
              text: JSON.stringify({
                title: `${payload.roomName}门后的低语`,
                summary: `${a.name}与${b.name}在${payload.roomName}私下提到新来访客和Z。`,
                tension_hint: "suspicious",
                lines: [
                  { speakerId: a.id, text: "刚来的那个访客今天到处举着相机拍照，你留意点。" },
                  { speakerId: b.id, text: "别在门口说这些，万一让Z听见又要追问旧相册的事。" },
                  { speakerId: a.id, text: "总之最近把花材单和照片收好，别留明面上的话柄。" },
                ],
              }),
            };
          }
          return { text: JSON.stringify({ override_location: null, reason: "", approach_player: false, opening_line: "", phone_message: null }) };
        }),
    }),
  });
  app.server.listen(0, "127.0.0.1");
  await once(app.server, "listening");
  t.after(async () => {
    app.server.close();
    await once(app.server, "close");
    app.store.close();
  });
  const base = { worldId: "p2_world", runId: "p2_run", day: 2, period: 0, syncMode: "reference-v1" };
  const post = async (path, body = {}) => {
    const res = await fetch(`http://127.0.0.1:${app.server.address().port}/api/game/${path}`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Z-Memory": "1" },
      body: JSON.stringify({ ...base, ...body }),
    });
    return { status: res.status, ...(await res.json()) };
  };
  return { app, post, base };
}

test("LanPlay gateway whitelists eavesdrop and daily/stage-meeting", () => {
  assert.equal(allowed("memory", "POST", "/api/game/eavesdrop"), true);
  assert.equal(allowed("memory", "POST", "/api/game/daily/stage-meeting"), true);
});

test("eavesdrop rejects non-indoor rooms and strictly verifies >=2 real co-located actors before generating secret A2A", async (t) => {
  let llmCalls = 0;
  const { app, post } = await startFixture(t, {
    providerCall: async (req) => {
      llmCalls++;
      const payload = JSON.parse(req.messages[1].content);
      const [a, b] = payload.actors;
      return {
        text: JSON.stringify({
          title: "花店里的低声提醒",
          summary: `${a.name}和${b.name}在花店门后私下核对岛上风声。`,
          tension_hint: "suspicious",
          lines: [
            { speakerId: a.id, text: "那张采购单我早就收进柜子后面了，不会被人翻到。" },
            { speakerId: b.id, text: "外头那个新来的眼尖得很，别大意，这几天别提旧事。" },
            { speakerId: a.id, text: "明白，等傍晚收摊我再核一遍花材台。" },
          ],
        }),
      };
    },
  });

  const opened = await post("open", {
    details: { firstDay: { phase: "Complete", version: 2001, playerName: "小海", greeted: ["z", "xiaoxiaoqing", "zhou_bobo"] } },
  });
  assert.equal(opened.status, 200);

  // Outdoor scene is rejected
  const outdoor = await post("eavesdrop", { roomPlace: "Street" });
  assert.equal(outdoor.status, 400);

  // FlowerShop has only xiaoxiaoqing on default Day 2 Morning -> must NOT hallucinate A2A
  const solo = await post("eavesdrop", { roomPlace: "FlowerShop" });
  assert.equal(solo.status, 200, solo.error);
  assert.equal(solo.eavesdrop.heard, false);
  assert.equal(solo.eavesdrop.reason, "room_not_occupied_by_pair");
  assert.deepEqual(solo.eavesdrop.actors, ["xiaoxiaoqing"]);
  assert.equal(llmCalls, 0);

  // BarInterior is completely empty on Day 2 Morning
  const empty = await post("eavesdrop", { roomPlace: "BarInterior" });
  assert.equal(empty.status, 200);
  assert.equal(empty.eavesdrop.heard, false);
  assert.deepEqual(empty.eavesdrop.actors, []);
  assert.equal(llmCalls, 0);

  // Stage a real co-located meeting in FlowerShop (zhou_bobo joins xiaoxiaoqing)
  const staged = await post("daily/stage-meeting", {
    roomPlace: "FlowerShop",
    hostId: "xiaoxiaoqing",
    visitorId: "zhou_bobo",
    reason: "来花店低声提醒晴野收好旧照片",
  });
  assert.equal(staged.status, 200, staged.error);
  assert.equal(staged.meeting.staged, true);
  assert.equal(staged.meeting.actors.includes("xiaoxiaoqing"), true);
  assert.equal(staged.meeting.actors.includes("zhou_bobo"), true);
  assert.equal(app.engine.world("p2_world").actors.zhou_bobo.scene, "flower_shop");

  // Now eavesdropping FlowerShop succeeds with real A2A lines and strict epistemic isolation
  const heard = await post("eavesdrop", { roomPlace: "FlowerShop" });
  assert.equal(heard.status, 200, heard.error);
  assert.equal(heard.eavesdrop.heard, true);
  assert.equal(heard.eavesdrop.lines.length, 3);
  assert.equal(heard.eavesdrop.tensionHint, "suspicious");
  assert.equal(llmCalls, 1);

  const world = app.engine.world("p2_world");
  const events = app.engine.records(world, "event");
  const secretLines = events.filter((e) => e.channel === "secret_room_a2a");
  assert.equal(secretLines.length, 3);
  for (const e of secretLines) {
    assert.deepEqual([...e.visible].sort(), ["xiaoxiaoqing", "zhou_bobo"]);
    assert.deepEqual([...e.disclose_to].sort(), ["xiaoxiaoqing", "zhou_bobo"]);
    assert.equal(e.visible.includes("player"), false, "NPCs must NOT know player overheard");
  }
  const playerObs = events.filter((e) => e.channel === "wall_eavesdrop");
  assert.equal(playerObs.length, 1);
  assert.deepEqual(playerObs[0].visible, ["player"]);
  assert.deepEqual(playerObs[0].disclose_to, ["player"]);
});

test("verified photo evidence syncs as fact before utterance and reference-v1 preserves emotion & world_suspicion", async (t) => {
  let seenPhotoFact = false;
  const { app, post } = await startFixture(t, {
    decide: (ctx) => {
      const serialized = JSON.stringify(ctx);
      if (serialized.includes("当面出示实拍照片物证") && serialized.includes("花材采购单")) {
        seenPhotoFact = true;
      }
      return {
        dialogue: "你……你怎么拍到了花店柜后的那张采购单？那只是旧货清单。",
        action: { option_id: "wait_here" },
        info: {
          emotion: "anxious",
          changes: {
            world_suspicion: {
              delta: 12,
              reason: "玩家当面出示了拍到的异常采购单照片",
              source_event_ids: [ctx.interaction.source_event_id],
            },
          },
          support_willingness: "considering",
        },
      };
    },
  });

  await post("open", {
    details: { firstDay: { phase: "Complete", version: 2001, playerName: "小海", greeted: ["z", "xiaoxiaoqing"] } },
  });
  await post("focus", { actorId: "xiaoxiaoqing" });

  // 1. Sync verified photo observation fact
  const obs = await post("sync", {
    eventData: {
      id: "ev_photo_obs_1",
      seq: 1,
      day: 2,
      period: 0,
      kind: "observation",
      verified: true,
      conversationId: "conv_photo",
      locationId: "flower_shop",
      text: "【当面出示实拍照片物证】小海向晴野当面递出了自己拍下的照片「异常花材采购单」。",
      gist: "玩家当面出示了异常花材采购单照片。",
      observers: ["xiaoxiaoqing", "player"],
      discloseTo: ["xiaoxiaoqing", "player"],
    },
  });
  assert.equal(obs.status, 200, obs.error);
  const storedObs = app.engine.event("p2_world", "ev_photo_obs_1");
  assert.equal(storedObs.kind, "fact");

  // 2. Sync player utterance presenting the photo
  const utt = await post("sync", {
    eventData: {
      id: "ev_photo_utt_2",
      seq: 2,
      day: 2,
      period: 0,
      kind: "utterance",
      speakerId: "player",
      recipientId: "xiaoxiaoqing",
      conversationId: "conv_photo",
      channel: "private_player_chat",
      locationId: "flower_shop",
      text: "（向晴野出示照片「异常花材采购单」）这张单子上的公司落款是什么？",
      observers: ["player", "xiaoxiaoqing"],
    },
  });
  assert.equal(utt.status, 200, utt.error);

  // 3. Request authoritative NPC reply and verify reference-v1 preserves emotion & world_suspicion
  const reply = await post("utterance", {
    requestId: "req_photo_1",
    actorId: "xiaoxiaoqing",
    recipientId: "player",
    conversationId: "conv_photo",
    sourceEventId: "ev_photo_utt_2",
    locationId: "flower_shop",
    channel: "private_player_chat",
  });
  assert.equal(reply.status, 200, reply.error);
  assert.equal(seenPhotoFact, true, "Actor context must receive the verified photo observation fact");
  assert.equal(reply.result.emotion, "anxious", "reference-v1 reply must expose authoritative emotion");

  // Commit the reply and confirm reference-v1 checkpoint exposes updated info.world_suspicion & info.emotion
  const ack = await post("sync", {
    eventData: {
      id: "ev_photo_ack_3",
      seq: 3,
      day: 2,
      period: 0,
      kind: "utterance",
      speakerId: "xiaoxiaoqing",
      recipientId: "player",
      conversationId: "conv_photo",
      channel: "private_player_chat",
      locationId: "flower_shop",
      text: reply.result.dialogue,
      proposalId: reply.proposalId,
      observers: ["xiaoxiaoqing", "player"],
    },
  });
  assert.equal(ack.status, 200, ack.error);
  const cp = JSON.parse(ack.checkpoint);
  assert.equal(cp.world.actors.xiaoxiaoqing.info.emotion, "anxious");
  assert.ok(cp.world.actors.xiaoxiaoqing.info.world_suspicion >= 12);
});

test("Day 2+ daily/pulse organically ensures at least one real indoor co-located pair", async (t) => {
  const { post } = await startFixture(t);
  await post("open", {
    details: { firstDay: { phase: "Complete", version: 2001, playerName: "小海", greeted: ["z", "xiaoxiaoqing"] } },
  });
  const pulsed = await post("daily/pulse", { metActors: ["z", "xiaoxiaoqing"] });
  assert.equal(pulsed.status, 200, pulsed.error);
  const cp = JSON.parse(pulsed.checkpoint);
  // Day 2 Morning -> zhou_bobo organically visits xiaoxiaoqing at FlowerShop
  assert.equal(cp.daily.overrides.zhou_bobo.place, "FlowerShop");
  assert.equal(cp.daily.overrides.zhou_bobo.meeting, true);

  const heard = await post("eavesdrop", { roomPlace: "FlowerShop" });
  assert.equal(heard.status, 200, heard.error);
  assert.equal(heard.eavesdrop.heard, true);
});
