import { randomUUID } from "node:crypto";
import { ANCHOR_MAP, PERIOD_LABELS, ensureDailyState, isDailyMode, scheduledSlot } from "./daily-life.mjs";
import { parseObject } from "./natural-memory.mjs";
import { TurnError } from "./policy.mjs";

export const INDOOR_PLACES = new Set([
  "FlowerShop",
  "Cafe",
  "PhotoStudio",
  "ResearchInterior",
  "CabinInterior",
  "VisitorCenter",
  "GeneralStore",
  "BarInterior",
  "ZHome",
  "ZBedroom",
  "CaptainHome",
  "LiTingHome",
  "ZiqingHome",
  "ZhouHome",
  "RestaurantInterior",
]);

export const PLACE_TO_ANCHOR = new Map();
export const LOCATION_TO_PLACE = new Map();
for (const anchor of ANCHOR_MAP.values()) {
  if (!PLACE_TO_ANCHOR.has(anchor.place)) PLACE_TO_ANCHOR.set(anchor.place, anchor);
  LOCATION_TO_PLACE.set(anchor.id, anchor.place);
}

const PLACE_NAMES_ZH = {
  FlowerShop: "花店",
  Cafe: "咖啡店",
  PhotoStudio: "照相馆",
  ResearchInterior: "研究所室内",
  CabinInterior: "森林小屋",
  VisitorCenter: "游客中心",
  GeneralStore: "杂货铺",
  BarInterior: "海风酒吧",
  ZHome: "Z 的家",
  ZBedroom: "Z 的卧室",
  CaptainHome: "留洋家",
  LiTingHome: "李庭家",
  ZiqingHome: "晴野家",
  ZhouHome: "周伯伯家",
  RestaurantInterior: "餐馆室内",
};

const bounded = (v, n) => typeof v === "string" && v.trim().length > 0 && v.trim().length <= n;

export function roomDisplayName(roomPlace, catalog) {
  if (PLACE_NAMES_ZH[roomPlace]) return PLACE_NAMES_ZH[roomPlace];
  const anchor = PLACE_TO_ANCHOR.get(roomPlace);
  if (anchor && catalog?.map?.places?.[anchor.id]?.name) return catalog.map.places[anchor.id].name;
  return roomPlace || "隔壁房间";
}

/**
 * Authoritative room-occupancy resolver aligned with Unity's SevenNpcSpawner & DailyLifeAgent.
 * Distinguishes indoor rooms (ResearchInterior / CabinInterior) from outdoor yards sharing a locationId.
 */
export function resolveActorPlace(world, actorId) {
  const actor = world?.actors?.[actorId];
  if (!actor) return null;
  if (actor.pending_action || world.focus?.actor === actorId) return null;

  const ov = world.daily?.overrides?.[actorId];
  if (ov && ov.day === world.day && ov.period === world.period && typeof ov.place === "string" && ov.place) {
    return ov.place;
  }

  if (actor.environment?.sceneId && actor.environment.movementState !== "unavailable") {
    const envLoc = actor.environment.locationId;
    if (!envLoc || envLoc === actor.scene) return actor.environment.sceneId;
  }

  if (isDailyMode(world)) {
    const slot = scheduledSlot(actorId, world.period);
    if (slot) {
      if (!actor.scene || actor.scene === slot.locationId) return slot.place;
    }
  }

  if (actor.scene && LOCATION_TO_PLACE.has(actor.scene)) {
    return LOCATION_TO_PLACE.get(actor.scene);
  }
  return null;
}

export function actorsInRoom(world, roomPlace, catalog) {
  if (!roomPlace || !world?.actors) return [];
  const present = [];
  for (const actorId of catalog.actors.keys()) {
    if (resolveActorPlace(world, actorId) === roomPlace) {
      present.push(actorId);
    }
  }
  return present;
}

/**
 * Stage a genuine co-located indoor meeting in MemoryLab world state (daily.overrides + actor.scene).
 * Used both for natural Day 2+ island visits and QA verification.
 */
export function stageRealMeeting(engine, catalog, dailyLife, params = {}) {
  const worldId = params.worldId;
  const runId = params.runId;
  const roomPlace = typeof params.roomPlace === "string" ? params.roomPlace.trim() : "";
  const visitorId = typeof params.visitorId === "string" ? params.visitorId.trim() : "";
  const hostId = typeof params.hostId === "string" ? params.hostId.trim() : "";
  const reason = bounded(params.reason, 160) ? params.reason.trim() : "顺路进来低声商量近况";

  const w0 = engine.world(worldId);
  if (!w0.active || (runId && w0.runId !== runId)) throw new TurnError("请求属于已取消的时间线");
  if (!INDOOR_PLACES.has(roomPlace)) throw new TurnError("该地点不支持室内密谈布景");
  const anchor = PLACE_TO_ANCHOR.get(roomPlace);
  if (!anchor || !catalog.map.places[anchor.id]) throw new TurnError("室内地点缺少合法地图锚点");
  if (!catalog.actors.has(visitorId)) throw new TurnError("未知来访角色");
  if (hostId && !catalog.actors.has(hostId)) throw new TurnError("未知主人角色");
  if (hostId && hostId === visitorId) throw new TurnError("密谈需要两位不同的岛民");

  dailyLife.applySchedulePositions(worldId);
  const w = engine.world(worldId);
  const daily = ensureDailyState(w);
  const placeName = roomDisplayName(roomPlace, catalog);
  const baseX = Number.isFinite(anchor.x) ? anchor.x : 0;

  const placeActor = (actorId, xOffset, actorReason) => {
    const actor = w.actors[actorId];
    if (!actor) return;
    if (actor.pending_action) throw new TurnError(`${catalog.actor(actorId).name}正在执行行程动作，暂不能安排室内会面`);
    daily.overrides[actorId] = {
      day: w.day,
      period: w.period,
      locationId: anchor.id,
      place: roomPlace,
      x: Math.round((baseX + xOffset) * 100) / 100,
      reason: actorReason,
      meeting: true,
    };
    actor.scene = anchor.id;
    actor.agenda = { summary: actorReason, updatedHour: w.hour };
  };

  if (hostId) {
    const hostCurrentPlace = resolveActorPlace(w, hostId);
    if (hostCurrentPlace !== roomPlace) {
      placeActor(hostId, -1.25, `留在${placeName}接待来访并低声交流`);
    }
  }
  placeActor(visitorId, 1.35, reason);
  engine.save(w);

  const present = actorsInRoom(engine.world(worldId), roomPlace, catalog);
  return {
    meeting: {
      staged: true,
      roomPlace,
      locationId: anchor.id,
      roomName: placeName,
      actors: present,
      actorNames: present.map((id) => catalog.actor(id).name),
    },
  };
}

/**
 * Generates a real, grounded, behind-closed-doors A2A exchange between two actors genuinely
 * co-located inside `roomPlace`, persists epistemic-isolated memories (actors remember their own
 * private chat and do NOT know the player overheard; player receives a player-only observation).
 */
export async function eavesdropRoom(engine, catalog, provider, dailyLife, params = {}) {
  const worldId = params.worldId;
  const runId = params.runId;
  const roomPlace = typeof params.roomPlace === "string" ? params.roomPlace.trim() : "";

  const w0 = engine.world(worldId);
  if (!w0.active || (runId && w0.runId !== runId)) throw new TurnError("请求属于已取消的时间线");
  if (!roomPlace || !INDOOR_PLACES.has(roomPlace)) {
    throw new TurnError("只有封闭室内房间才支持贴墙偷听");
  }

  dailyLife.applySchedulePositions(worldId);
  const w = engine.world(worldId);
  const anchor = PLACE_TO_ANCHOR.get(roomPlace);
  const locationId = anchor?.id || (typeof params.locationId === "string" ? params.locationId : "");
  const roomName = roomDisplayName(roomPlace, catalog);

  // Strict real-world truth check: verify >=2 actors are actually inside this room right now.
  const present = actorsInRoom(w, roomPlace, catalog);
  if (present.length < 2) {
    return {
      eavesdrop: {
        heard: false,
        reason: "room_not_occupied_by_pair",
        roomPlace,
        locationId,
        roomName,
        actors: present,
        actorNames: present.map((id) => catalog.actor(id).name),
        lines: [],
      },
    };
  }

  // Prefer requested pair only if BOTH are verified present inside the room right now.
  let pair = present.slice(0, 2);
  if (Array.isArray(params.actorIds) && params.actorIds.length >= 2) {
    const requested = [...new Set(params.actorIds.filter((id) => present.includes(id)))];
    if (requested.length >= 2) pair = requested.slice(0, 2);
  }
  const [actorA, actorB] = pair;
  const nameA = catalog.actor(actorA).name;
  const nameB = catalog.actor(actorB).name;

  if (!provider?.publicConfig?.().configured) {
    throw new TurnError("尚未配置模型，无法生成隔墙对话");
  }

  const buildActorBrief = (actorId, peerId) => {
    const actorState = w.actors[actorId];
    const rel = actorState.peer_relations?.[peerId] || { affinity: 50, trust: 50 };
    const selected = engine.memory.select(w, actorId, `${roomName} ${catalog.actor(peerId).name} Z 岛上`, 5);
    const facts = engine.memory.facts(w, actorId).slice(-5);
    return {
      id: actorId,
      name: catalog.actor(actorId).name,
      role: catalog.actor(actorId).occupation || "",
      emotion: actorState.info?.emotion || "relaxed",
      worldSuspicion: actorState.info?.world_suspicion ?? 0,
      relationToPeer: { affinity: rel.affinity, trust: rel.trust },
      recentMemories: selected.selected.map((m) => m.summary),
      knownFacts: facts.map((f) => f.summary),
      overrideReason: w.daily?.overrides?.[actorId]?.reason || "",
    };
  };

  const systemPrompt =
    "你是《来自月亮的 Z》海岛世界后台导演。两位岛民此刻正独处在一间关着门的室内房间里低声私聊，房间里没有玩家，他们完全不知道门外有人贴墙偷听。\n" +
    `角色A（${actorA} / ${nameA}）设定：\n${catalog.prompt(actorA)}\n\n` +
    `角色B（${actorB} / ${nameB}）设定：\n${catalog.prompt(actorB)}\n\n` +
    "生成规则：\n" +
    "1. 严格保持两位人物各自的口吻、秘密边界、立场与相互关系。因为是私下关门交谈，可以比当着外人的面更直白、露出一丝对Z、新来访客、岛上异常或彼此顾虑的真实态度，但不得违背人物设定或捏造未发生的大事件。\n" +
    "2. 严格输出 3 句交替对话（lines 长度为 3，speakerId 只能取角色A或角色B，且两人都必须至少发言 1 次）。\n" +
    "3. 每句 text 为纯口语台词，12 至 52 字，严禁出现括号动作描写、舞台提示或任何系统术语（如好感度、怀疑度、剧本、NPC）。\n" +
    "4. 输出严格 JSON：{title, summary, tension_hint, lines:[{speakerId, text}]}。title不超过16字，summary不超过60字，tension_hint为calm/uneasy/suspicious三选一。";

  const userPayload = {
    day: w.day,
    period: PERIOD_LABELS[w.period] || "上午",
    roomPlace,
    roomName,
    actors: [buildActorBrief(actorA, actorB), buildActorBrief(actorB, actorA)],
  };

  let generated = null;
  let lastErr = null;
  for (let attempt = 0; attempt < 2; attempt++) {
    try {
      const request = provider.request(
        [
          { role: "system", content: systemPrompt },
          { role: "user", content: JSON.stringify(userPayload) },
        ],
        { json: true, maxTokens: 700 },
      );
      const response = await provider.call(request, { signal: AbortSignal.timeout(22000) });
      if (response.finishReason && !["stop", "completed"].includes(response.finishReason)) {
        throw new TurnError("隔墙对话输出未完成");
      }
      const parsed = parseObject(response.text);
      if (!Array.isArray(parsed?.lines) || parsed.lines.length < 2 || parsed.lines.length > 4) {
        throw new TurnError("隔墙对话句数不合规");
      }
      const cleanLines = parsed.lines
        .map((line) => ({
          speakerId: typeof line?.speakerId === "string" ? line.speakerId.trim() : "",
          text: typeof line?.text === "string" ? line.text.trim() : "",
        }))
        .filter((line) => pair.includes(line.speakerId) && line.text.length >= 4 && line.text.length <= 120);
      if (cleanLines.length < 2 || new Set(cleanLines.map((l) => l.speakerId)).size < 2) {
        throw new TurnError("隔墙对话需包含两位同室岛民的真实发言");
      }
      generated = {
        title: bounded(parsed.title, 32) ? parsed.title.trim() : `${roomName}门后的低声交谈`,
        summary: bounded(parsed.summary, 120)
          ? parsed.summary.trim()
          : `${nameA}与${nameB}在${roomName}内私下交谈。`,
        tensionHint: ["calm", "uneasy", "suspicious"].includes(parsed.tension_hint)
          ? parsed.tension_hint
          : "uneasy",
        lines: cleanLines.slice(0, 4).map((l) => ({
          speakerId: l.speakerId,
          speakerName: catalog.actor(l.speakerId).name,
          text: l.text,
        })),
      };
      break;
    } catch (err) {
      lastErr = err;
    }
  }
  if (!generated) {
    throw lastErr instanceof TurnError ? lastErr : new TurnError("隔墙对话生成失败，请稍后重试");
  }

  // Re-verify world is still valid after async LLM call
  const current = engine.world(worldId);
  if (!current.active || (runId && current.runId !== runId)) {
    throw new TurnError("请求属于已取消的时间线");
  }

  const recordingId = `eavesdrop_${worldId}_d${current.day}_p${current.period}_${randomUUID().replaceAll("-", "").slice(0, 8)}`;
  const conversationId = `secret_${recordingId}`;

  // 1. Persist each spoken A2A line strictly within [actorA, actorB] knowledge boundary.
  // Neither NPC knows the player was listening outside the wall!
  for (let i = 0; i < generated.lines.length; i++) {
    const line = generated.lines[i];
    const recipient = line.speakerId === actorA ? actorB : actorA;
    engine.addEvent(worldId, {
      id: `${recordingId}_l${i + 1}`,
      text: line.text,
      kind: "claim",
      speaker: line.speakerId,
      recipient,
      visible: [actorA, actorB],
      disclose_to: [actorA, actorB],
      channel: "secret_room_a2a",
      conversationId,
      location: locationId,
      importance: 3,
    });
  }

  // 2. Persist a player-only observation recording what the player overheard through the wall.
  const transcript = generated.lines.map((l) => `${l.speakerName}：「${l.text}」`).join("\n");
  const playerObsText = `【隔墙偷听】你在${roomName}外贴墙听见${nameA}与${nameB}的私下交谈：\n${transcript}`;
  engine.addEvent(worldId, {
    id: `${recordingId}_player`,
    text: playerObsText,
    kind: "observation",
    speaker: "engine",
    visible: ["player"],
    disclose_to: ["player"],
    channel: "wall_eavesdrop",
    conversationId,
    location: locationId,
    gist: generated.summary,
    importance: 3,
  });

  const tensionImpact =
    generated.tensionHint === "suspicious" ? 0.28 : generated.tensionHint === "uneasy" ? 0.16 : 0.08;

  return {
    eavesdrop: {
      heard: true,
      id: recordingId,
      roomPlace,
      locationId,
      roomName,
      title: generated.title,
      summary: generated.summary,
      actors: [actorA, actorB],
      actorNames: [nameA, nameB],
      lines: generated.lines,
      transcript,
      tensionHint: generated.tensionHint,
      tensionImpact,
    },
  };
}
