import test from "node:test";
import assert from "node:assert/strict";
import { once } from "node:events";
import { createServer } from "../server.mjs";
import { ANCHOR_MAP, DAILY_SPOTS, PERIOD_NAMES, scheduledSlot } from "../lib/daily-life.mjs";

const ALL_ACTORS = ["z", "liyuan", "liting", "axing", "zhengyi", "xiaoxiaoqing", "linxu", "zhou_bobo"];

test("4-period schedule covers all 8 actors with valid anchors and unlimited multi-day past Day 7", async (t) => {
  const app = createServer({ dbPath: ":memory:", backgroundEnabled: false });
  app.server.listen(0, "127.0.0.1");
  await once(app.server, "listening");
  t.after(async () => {
    app.server.close();
    await once(app.server, "close");
    app.store.close();
  });

  for (const actorId of ALL_ACTORS) {
    for (let p = 0; p < 4; p++) {
      const slot = scheduledSlot(actorId, p);
      assert.ok(slot, `Missing schedule slot for ${actorId} at ${PERIOD_NAMES[p]}`);
      assert.ok(app.catalog.map.places[slot.locationId], `Unknown map place ${slot.locationId}`);
      assert.ok(ANCHOR_MAP.has(slot.locationId), `Missing Unity anchor for ${slot.locationId}`);
    }
  }
  assert.equal(DAILY_SPOTS.length, 16);

  const post = async (path, body = {}) => {
    const r = await fetch(`http://127.0.0.1:${app.server.address().port}/api/game/${path}`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Z-Memory": "1" },
      body: JSON.stringify({ worldId: "multi_day", runId: "run_sched", syncMode: "reference-v1", ...body }),
    });
    const json = await r.json();
    assert.equal(r.status, 200, json.error);
    return json;
  };

  await post("open", {
    day: 2,
    period: 0,
    details: { firstDay: { phase: "Complete", version: 2001, playerName: "小海", greeted: ["z", "liting", "zhengyi"] } },
  });
  assert.equal(app.engine.world("multi_day").actors.liting.scene, "cafe");
  assert.equal(app.engine.world("multi_day").actors.zhengyi.scene, "visitor_center");

  let seq = 0;
  await post("sync", {
    day: 2,
    period: 2,
    eventData: { id: "clk_1", seq: ++seq, day: 2, period: 2, kind: "clock" },
  });
  assert.equal(app.engine.world("multi_day").actors.liting.scene, "seafront_rest");
  assert.equal(app.engine.world("multi_day").actors.zhengyi.scene, "main_street");

  await post("sync", {
    day: 2,
    period: 3,
    eventData: { id: "clk_2", seq: ++seq, day: 2, period: 3, kind: "clock" },
  });
  assert.equal(app.engine.world("multi_day").actors.zhengyi.scene, "sea_breeze_bar");
  assert.equal(app.engine.world("multi_day").actors.liting.scene, "liting_home");

  // Unlimited multi-day progression past Day 7 (Day 8 -> Day 12)
  for (const nextDay of [8, 9, 12]) {
    const synced = await post("sync", {
      day: nextDay,
      period: 0,
      eventData: { id: `clk_d${nextDay}`, seq: ++seq, day: nextDay, period: 0, kind: "clock" },
    });
    const ref = JSON.parse(synced.checkpoint);
    assert.equal(ref.version, 3);
    assert.equal(ref.world.day, nextDay);
    assert.equal(typeof ref.world.epoch, "number");
  }

  // Also verify engine.day() has no Day 7 cap
  app.engine.create("lab_unlimited");
  for (let i = 0; i < 10; i++) app.engine.day("lab_unlimited");
  assert.equal(app.engine.world("lab_unlimited").day, 11);
});

test("selective AI pulse overrides location, enforces proactive phone caps & met-only guard, and supports consumption", async (t) => {
  let llmCalls = 0;
  const app = createServer({
    dbPath: ":memory:",
    backgroundEnabled: false,
    providerFactory: () => ({
      mode: "simulated",
      config: {},
      publicConfig: () => ({ configured: true }),
      request: (messages) => ({ messages }),
      call: async (req) => {
        llmCalls++;
        const payload = JSON.parse(req.messages[1].content);
        if (payload.playerMessage) {
          return { text: JSON.stringify({ reply: "收到啦，我在海滨木栈道等你，慢慢走过来就好。" }) };
        }
        return {
          text: JSON.stringify({
            override_location: "boardwalk_bench",
            reason: "想起昨天的聊天，去栈道长椅吹风等你",
            approach_player: true,
            opening_line: "你也来栈道这边看海啦？",
            phone_message: {
              title: "栈道见",
              text: "今天海风很舒服，我先去海滨栈道长椅那边坐一会儿，有空来找我聊聊。",
            },
          }),
        };
      },
    }),
  });
  app.server.listen(0, "127.0.0.1");
  await once(app.server, "listening");
  t.after(async () => {
    app.server.close();
    await once(app.server, "close");
    app.store.close();
  });

  const post = async (path, body = {}, expectOk = true) => {
    const r = await fetch(`http://127.0.0.1:${app.server.address().port}/api/game/${path}`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Z-Memory": "1" },
      body: JSON.stringify({ worldId: "outreach_world", runId: "run_outreach", day: 2, period: 0, syncMode: "reference-v1", ...body }),
    });
    const json = await r.json();
    if (expectOk) assert.equal(r.status, 200, json.error);
    else assert.notEqual(r.status, 200);
    return json;
  };

  await post("open", {
    details: { firstDay: { phase: "Complete", version: 2001, playerName: "小海", greeted: ["z"] } },
  });

  // Add a recent conversation with unmet/met actors; mark liting & axing with recent events,
  // but keep axing UNMET in metActors/chat to verify unmet guard, then test 2-per-day cap.
  await post("sync", {
    eventData: {
      id: "chat_liting_1",
      seq: 1,
      day: 2,
      period: 0,
      kind: "utterance",
      speakerId: "player",
      recipientId: "liting",
      conversationId: "conv_lt",
      channel: "private_player_chat",
      locationId: "cafe",
      text: "早上好李庭，今天咖啡很香",
      observers: ["player", "liting"],
    },
  });

  const pulsed = await post("daily/pulse", { metActors: ["z", "liting"] });
  const cp1 = JSON.parse(pulsed.checkpoint);
  assert.ok(llmCalls >= 1 && llmCalls <= 2, "Only triggered actors (max 2) invoke LLM");
  assert.equal(cp1.daily.overrides.z.locationId, "boardwalk_bench");
  assert.equal(cp1.daily.overrides.z.place, "Boardwalk");
  assert.equal(app.engine.world("outreach_world").actors.z.scene, "boardwalk_bench");
  assert.equal(cp1.daily.outreach.length, 2);
  assert.equal(cp1.daily.approaches.z.consumed, false);

  // Idempotent repeat pulse in same (day, period) makes zero additional LLM calls
  const callsBeforeRepeat = llmCalls;
  await post("daily/pulse", { metActors: ["z", "liting"] });
  assert.equal(llmCalls, callsBeforeRepeat);

  // Consume on-sight approach
  const consumed = await post("daily/approach-consumed", { actorId: "z" });
  assert.equal(JSON.parse(consumed.checkpoint).daily.approaches.z.consumed, true);

  // Advance to Afternoon on same Day 2: even if a 3rd met actor triggers, daily phone cap (2/day) prevents a 3rd proactive text
  await post("sync", {
    day: 2,
    period: 1,
    eventData: {
      id: "chat_linxu_1",
      seq: app.engine.world("outreach_world").seq + 1,
      day: 2,
      period: 1,
      kind: "utterance",
      speakerId: "player",
      recipientId: "linxu",
      conversationId: "conv_lx",
      channel: "private_player_chat",
      locationId: "dock",
      text: "船长午后忙吗？",
      observers: ["player", "linxu"],
    },
  });
  const pulsedAfternoon = await post("daily/pulse", { day: 2, period: 1, metActors: ["z", "liting", "linxu"] });
  const cp2 = JSON.parse(pulsedAfternoon.checkpoint);
  assert.equal(cp2.daily.sentPhoneCount, 2, "Proactive phone messages stay strictly capped at 2 per day");
  assert.equal(cp2.daily.outreach.length, 2);

  // Explicit force=true QA pulse bypasses idempotency & organic cap for developer testing
  const callsBeforeForce = llmCalls;
  const forcedAfternoon = await post("daily/pulse", { day: 2, period: 1, metActors: ["z", "liting", "linxu"], force: true });
  assert.ok(llmCalls > callsBeforeForce, "force=true re-runs pulse for QuickVerify QA testing");
  assert.ok(JSON.parse(forcedAfternoon.checkpoint).daily.outreach.length > 2);

  // Unmet actor cannot be messaged on phone; met actor two-way phone reply persists in memory & is idempotent
  await post("phone/reply", { requestId: "req_unmet", actorId: "liyuan", text: "你好梨园", metActors: ["z", "liting"] }, false);
  const reply1 = await post("phone/reply", { requestId: "req_z_1", actorId: "z", text: "我刚看到消息，马上过来找你！", metActors: ["z", "liting"] });
  assert.equal(reply1.phoneReply.actorId, "z");
  assert.match(reply1.phoneReply.text, /木栈道/);
  const callsAfterReply = llmCalls;
  const replayReply = await post("phone/reply", { requestId: "req_z_1", actorId: "z", text: "我刚看到消息，马上过来找你！", metActors: ["z", "liting"] });
  assert.equal(replayReply.phoneReply.text, reply1.phoneReply.text);
  assert.equal(llmCalls, callsAfterReply, "Duplicate phone requestId must replay cached reply without extra LLM call");

  // Verify Z's memory bank contains the phone conversation
  const zMem = app.engine.memory.inspect(app.engine.world("outreach_world"), "z");
  assert.ok(zMem.memories.some((m) => m.content.includes("马上过来找你")), "Phone reply must enter NPC memory");
});

test("Day 2+ dynamic daily_* tasks support inspect_spot/visit_place/take_photo, survive checkpoint restore, and allow sequential tasks", async (t) => {
  let taskRound = 0;
  const app = createServer({
    dbPath: ":memory:",
    backgroundEnabled: false,
    providerFactory: () => ({
      mode: "simulated",
      config: {},
      publicConfig: () => ({ configured: true }),
      request: (messages) => ({ messages }),
      call: async () => {
        taskRound++;
        if (taskRound === 1) {
          return {
            text: JSON.stringify({
              title: "花店与海湾的午后",
              description: "帮忙看看花材台，再去木栈道拍一张照片",
              steps: [
                { type: "inspect_spot", target: "spot_flower_bench", label: "查看花店花材台" },
                { type: "visit_place", target: "Boardwalk", label: "前往海滨木栈道" },
                { type: "take_photo", target: "Boardwalk", label: "在木栈道拍下海景" },
              ],
            }),
          };
        }
        return {
          text: JSON.stringify({
            title: "码头的顺手帮忙",
            description: "去码头看看物资箱",
            steps: [{ type: "inspect_spot", target: "spot_harbor_crates", label: "整理码头物资箱" }],
          }),
        };
      },
    }),
    decide: (c) => {
      const offer = c.available_actions.find((a) => a.type === "offer_task" && a.parameters.task_id.startsWith("daily_")) || c.available_actions[0];
      return {
        dialogue: "正好有件小事想请你搭把手。",
        action: { action_id: offer.id, type: offer.type, target: offer.target, parameters: offer.parameters, description: "发布日常小委托" },
        info: structuredClone(c.character_state.info),
      };
    },
  });
  app.server.listen(0, "127.0.0.1");
  await once(app.server, "listening");
  t.after(async () => {
    app.server.close();
    await once(app.server, "close");
    app.store.close();
  });

  const base = { worldId: "daily_tasks", runId: "run_dt_1", day: 2, period: 1, syncMode: "reference-v1" };
  let fdVersion = 2002;
  const post = async (path, body = {}) => {
    const r = await fetch(`http://127.0.0.1:${app.server.address().port}/api/game/${path}`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Z-Memory": "1" },
      body: JSON.stringify({
        ...base,
        details: { firstDay: { phase: "Complete", version: fdVersion, playerName: "小海", greeted: ["z", "xiaoxiaoqing", "linxu"] } },
        ...body,
      }),
    });
    const json = await r.json();
    assert.equal(r.status, 200, json.error);
    return json;
  };

  await post("open");
  await post("focus", { actorId: "xiaoxiaoqing" });
  await post("sync", {
    eventData: {
      id: "ask_help_1",
      seq: app.engine.world(base.worldId).seq + 1,
      day: 2,
      period: 1,
      kind: "utterance",
      speakerId: "player",
      recipientId: "xiaoxiaoqing",
      conversationId: "conv_qingye",
      channel: "private_player_chat",
      locationId: "flower_shop",
      text: "晴野，今天花店有什么需要我帮忙的小事吗？",
      observers: ["player", "xiaoxiaoqing"],
    },
  });
  const proposed = await post("utterance", {
    actorId: "xiaoxiaoqing",
    recipientId: "player",
    conversationId: "conv_qingye",
    scene: "FlowerShop",
    locationId: "flower_shop",
  });
  await post("sync", {
    eventData: {
      id: "offer_commit_1",
      seq: app.engine.world(base.worldId).seq + 1,
      day: 2,
      period: 1,
      kind: "utterance",
      speakerId: "xiaoxiaoqing",
      recipientId: "player",
      conversationId: "conv_qingye",
      proposalId: proposed.proposalId,
      channel: "private_player_chat",
      locationId: "flower_shop",
      text: proposed.text,
      observers: ["player", "xiaoxiaoqing"],
    },
  });

  const defs = app.engine.tasks.dynamicDefinitions(base.worldId);
  assert.equal(defs.length, 1);
  const task1 = defs[0];
  assert.match(task1.id, /^daily_/);
  assert.equal(app.engine.tasks.state(base.worldId, task1.id).status, "offered");

  await post("task/respond", { taskId: task1.id, accepted: true });
  await post("task/receipt", {
    taskId: task1.id,
    stepId: "step_1",
    receiptId: "r_step_1",
    succeeded: true,
    performerId: "player",
    details: { action: "inspect_spot", target: "spot_flower_bench", evidence_id: "spot_spot_flower_bench" },
  });
  await post("task/receipt", {
    taskId: task1.id,
    stepId: "step_2",
    receiptId: "r_step_2",
    succeeded: true,
    performerId: "player",
    details: { action: "visit_place", target: "Boardwalk", evidence_id: "visit_Boardwalk" },
  });

  // Portable checkpoint save + restore with active daily_* task must pass AJV + semantic validator
  const portable = await post("checkpoint", { portable: true });
  base.runId = "run_dt_2";
  await post("open", { checkpoint: portable.checkpoint });

  fdVersion = 2003;
  const done = await post("task/receipt", {
    taskId: task1.id,
    stepId: "step_3",
    receiptId: "r_step_3",
    succeeded: true,
    performerId: "player",
    details: {
      firstDay: {
        phase: "Complete",
        version: fdVersion,
        playerName: "小海",
        greeted: ["z", "xiaoxiaoqing", "linxu"],
        place: "Boardwalk",
        photoIds: ["photo_boardwalk_1"],
      },
      action: "take_photo",
      target: "Boardwalk",
      evidence_id: "photo_boardwalk_1",
    },
  });
  assert.equal(JSON.parse(done.checkpoint).tasks.state.find((r) => r.task === task1.id).status, "completed");

  // After completing task1, another actor can generate and offer a second daily_* task!
  await post("focus", { actorId: "linxu" });
  await post("sync", {
    eventData: {
      id: "ask_help_2",
      seq: app.engine.world(base.worldId).seq + 1,
      day: 2,
      period: 1,
      kind: "utterance",
      speakerId: "player",
      recipientId: "linxu",
      conversationId: "conv_linxu",
      channel: "private_player_chat",
      locationId: "dock",
      text: "留洋船长，码头有什么需要搭把手的事吗？",
      observers: ["player", "linxu"],
    },
  });
  const proposed2 = await post("utterance", {
    actorId: "linxu",
    recipientId: "player",
    conversationId: "conv_linxu",
    scene: "Harbor",
    locationId: "dock",
  });
  await post("sync", {
    eventData: {
      id: "offer_commit_2",
      seq: app.engine.world(base.worldId).seq + 1,
      day: 2,
      period: 1,
      kind: "utterance",
      speakerId: "linxu",
      recipientId: "player",
      conversationId: "conv_linxu",
      proposalId: proposed2.proposalId,
      channel: "private_player_chat",
      locationId: "dock",
      text: proposed2.text,
      observers: ["player", "linxu"],
    },
  });
  const allDynamic = app.engine.tasks.dynamicDefinitions(base.worldId);
  assert.equal(allDynamic.length, 2);
  const linxuTask = allDynamic.find((t) => t.owner === "linxu");
  assert.ok(linxuTask);
  assert.equal(app.engine.tasks.state(base.worldId, linxuTask.id).status, "offered");
});

test("force=true QA pulse works in any Day 2+ period with zero prior chat, prioritizes co-located approach + phone outreach across repeated clicks, and surfaces LLM errors", async (t) => {
  let shouldFailLlm = false;
  let callIndex = 0;
  const app = createServer({
    dbPath: ":memory:",
    backgroundEnabled: false,
    providerFactory: () => ({
      mode: "simulated",
      config: {},
      publicConfig: () => ({ configured: true }),
      request: (messages) => ({ messages }),
      call: async (req) => {
        if (shouldFailLlm) throw new Error("upstream_timeout");
        callIndex++;
        const payload = JSON.parse(req.messages[1].content);
        if (payload.coLocatedWithPlayer) {
          return {
            text: JSON.stringify({
              override_location: null,
              reason: "看到玩家来到咖啡店，主动打招呼",
              approach_player: true,
              opening_line: "刚好你也来店里啦，今天新烘了一批豆子，要不要尝尝？",
              phone_message: null,
            }),
          };
        }
        return {
          text: JSON.stringify({
            override_location: callIndex % 2 === 1 ? "ancient_tree_square" : null,
            reason: "午后想去广场古树那边透透气",
            approach_player: false,
            opening_line: "",
            phone_message: {
              title: "午后小聚 #" + callIndex,
              text: "这会儿海风正好，我在岛上逛逛，有空随时找我聊聊呀。",
            },
          }),
        };
      },
    }),
  });
  app.server.listen(0, "127.0.0.1");
  await once(app.server, "listening");
  t.after(async () => {
    app.server.close();
    await once(app.server, "close");
    app.store.close();
  });

  const post = async (path, body = {}, expectOk = true) => {
    const r = await fetch(`http://127.0.0.1:${app.server.address().port}/api/game/${path}`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Z-Memory": "1" },
      body: JSON.stringify({
        worldId: "force_pulse_qa",
        runId: "run_force_qa",
        requestId: "req_" + Math.random().toString(36).slice(2, 10),
        day: 2,
        period: 1, // Day 2 Afternoon — zero prior chat, zero commitments!
        syncMode: "reference-v1",
        ...body,
      }),
    });
    const json = await r.json();
    if (expectOk) assert.equal(r.status, 200, json.error);
    else assert.notEqual(r.status, 200);
    return json;
  };

  // Fresh QuickVerify jump into Day 2 Afternoon at Cafe (Liting is in Cafe in Afternoon? Wait: let's check Cafe Morning or Street Afternoon where Zhengyi/Z are!)
  await post("open", {
    day: 2,
    period: 1,
    details: { firstDay: { phase: "Complete", version: 2001, playerName: "小海", greeted: ["z", "liting", "xiaoxiaoqing"] } },
  });

  // 1st Force Pulse in Day 2 Afternoon (player standing at Cafe or FlowerShop — Xiaoxiaoqing is at FlowerShop or Boardwalk; pass place="Cafe" or "Square")
  const p1 = await post("daily/pulse", {
    day: 2,
    period: 1,
    place: "Square",
    force: true,
    metActors: ALL_ACTORS,
  });
  assert.equal(p1.pulsed, true);
  assert.ok(Array.isArray(p1.pulseSummary?.updatedActors) && p1.pulseSummary.updatedActors.length >= 1, "Force pulse must evaluate >=1 actor even on fresh Day 2 Afternoon");
  const cp1 = JSON.parse(p1.checkpoint);
  const totalEffects1 =
    (cp1.daily?.outreach?.length || 0) +
    Object.keys(cp1.daily?.approaches || {}).length +
    Object.keys(cp1.daily?.overrides || {}).length;
  assert.ok(totalEffects1 >= 1, "Force pulse must produce observable outreach, approach, or override");

  // 2nd & 3rd consecutive Force Pulse clicks in the SAME (day=2, period=1) must keep working without SQLite ID collision or cap block!
  const p2 = await post("daily/pulse", { day: 2, period: 1, place: "Cafe", force: true, metActors: ALL_ACTORS });
  const p3 = await post("daily/pulse", { day: 2, period: 1, place: "Street", force: true, metActors: ALL_ACTORS });
  const cp3 = JSON.parse(p3.checkpoint);
  assert.ok((cp3.daily?.outreach?.length || 0) >= 2, "Repeated Force Pulse clicks can generate multiple unique phone messages for QA");

  // Upstream LLM failure during force=true must NOT be silently swallowed as ok:true!
  shouldFailLlm = true;
  const failed = await post("daily/pulse", { day: 2, period: 1, place: "Street", force: true, metActors: ALL_ACTORS }, false);
  assert.equal(failed.ok, false);
  assert.match(failed.error || "", /脉冲|模型|timeout/i);
});
