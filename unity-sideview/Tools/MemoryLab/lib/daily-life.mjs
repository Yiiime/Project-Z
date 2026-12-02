import { existsSync, readFileSync } from "node:fs";
import { randomUUID } from "node:crypto";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { parseObject } from "./natural-memory.mjs";
import { TurnError } from "./policy.mjs";

const MODULE_DIR = dirname(fileURLToPath(import.meta.url));
function resolveWorldDataPath(fileName) {
  const assetPath = resolve(MODULE_DIR, "../../../Assets/Seabreeze/Resources/Memory", fileName);
  if (existsSync(assetPath)) return assetPath;
  return resolve(MODULE_DIR, "../content/current/world", fileName);
}
const CHARACTERS_PATH = resolveWorldDataPath("characters.json");
const LOCATIONS_PATH = resolveWorldDataPath("locations.json");

export const PERIOD_NAMES = ["Morning", "Afternoon", "Evening", "Night"];
export const PERIOD_LABELS = ["上午", "午后", "傍晚", "夜晚"];

export const DAILY_SPOTS = [
  { id: "spot_flower_bench", place: "FlowerShop", location: "flower_shop", label: "查看花店花材台" },
  { id: "spot_cafe_storage", place: "Cafe", location: "cafe", label: "整理咖啡馆储物柜" },
  { id: "spot_cafe_counter", place: "Cafe", location: "cafe", label: "在咖啡馆吧台小憩" },
  { id: "spot_photo_backdrop", place: "PhotoStudio", location: "photo_studio", label: "查看照相馆布景与相框" },
  { id: "spot_harbor_crates", place: "Harbor", location: "dock", label: "整理码头物资箱" },
  { id: "spot_harbor_mooring", place: "Harbor", location: "dock", label: "清点船边绳缆与补给" },
  { id: "spot_visitor_ledger", place: "VisitorCenter", location: "visitor_center", label: "查看游客中心登记簿" },
  { id: "spot_research_generator", place: "ResearchInterior", location: "axing_lab", label: "检查研究所备用设备" },
  { id: "spot_research_rack", place: "Research", location: "axing_lab", label: "查看研究所外工具架" },
  { id: "spot_store_postbox", place: "GeneralStore", location: "grocery", label: "查看杂货铺代收信箱" },
  { id: "spot_cabin_maptable", place: "CabinInterior", location: "liyuan_home", label: "查看木屋海岛旧地图桌" },
  { id: "spot_bar_counter", place: "BarInterior", location: "sea_breeze_bar", label: "在海风酒吧吧台歇脚" },
  { id: "spot_boardwalk_bench", place: "Boardwalk", location: "boardwalk_bench", label: "在木栈道长椅看海" },
  { id: "spot_square_tree", place: "Square", location: "ancient_tree_square", label: "在市民广场古树下停留" },
  { id: "spot_summit_railing", place: "Summit", location: "hilltop_platform", label: "在山顶观景台远眺" },
  { id: "spot_beach_tide", place: "Beach", location: "beach", label: "在东南沙滩潮线边停留" },
];

export const DAILY_SPOT_MAP = new Map(DAILY_SPOTS.map((s) => [s.id, s]));

const rosterData = JSON.parse(readFileSync(CHARACTERS_PATH, "utf8"));
const navData = JSON.parse(readFileSync(LOCATIONS_PATH, "utf8"));

export const ANCHOR_MAP = new Map((navData.anchors || []).map((a) => [a.id, a]));
export const DAILY_PLACES = new Set([
  ...(navData.anchors || []).map((a) => a.place),
  ...DAILY_SPOTS.map((s) => s.place),
  "ForestCabin",
  "Research",
  "ForestPath1",
  "ForestPath2",
  "RestaurantInterior",
  "ZBedroom",
]);

const SCHEDULE_MAP = new Map(
  (rosterData.actors || []).map((actor) => [
    actor.id,
    Object.fromEntries((actor.dailySchedule || []).map((slot) => [slot.period, slot])),
  ]),
);

const bounded = (v, n) => typeof v === "string" && v.trim().length > 0 && v.trim().length <= n;

export function isDailyMode(world) {
  if (!world) return false;
  return world.day >= 2 || Boolean(world.firstDay && ["Complete", "DailyReady"].includes(world.firstDay.phase));
}

export function scheduledSlot(actorId, periodIndex) {
  const key = PERIOD_NAMES[Math.max(0, Math.min(3, Number(periodIndex) || 0))];
  const actorSlots = SCHEDULE_MAP.get(actorId);
  return actorSlots?.[key] || null;
}

export function ensureDailyState(world) {
  if (!world.daily || typeof world.daily !== "object") {
    world.daily = {
      day: world.day,
      period: world.period,
      pulsedKey: "",
      sentPhoneCount: 0,
      sentActors: [],
      overrides: {},
      approaches: {},
      outreach: [],
      phoneReplies: {},
      taskTriggers: [],
      remindedDay: 0,
    };
  }
  world.daily.sentActors ||= [];
  world.daily.overrides ||= {};
  world.daily.approaches ||= {};
  world.daily.outreach ||= [];
  world.daily.phoneReplies ||= {};
  world.daily.taskTriggers ||= [];
  world.daily.forceCursor = Number.isInteger(world.daily.forceCursor) ? world.daily.forceCursor : 0;
  if (world.daily.day !== world.day) {
    world.daily.day = world.day;
    world.daily.period = world.period;
    world.daily.sentPhoneCount = 0;
    world.daily.sentActors = [];
    world.daily.overrides = {};
    world.daily.approaches = {};
    world.daily.taskTriggers = [];
  } else {
    world.daily.period = world.period;
  }
  return world.daily;
}

export function validateDailyTask(raw, actor, capabilities, id, actorIds) {
  if (
    !raw ||
    !bounded(raw.title, 60) ||
    !bounded(raw.description, 240) ||
    !Array.isArray(raw.steps) ||
    raw.steps.length < 1 ||
    raw.steps.length > 3 ||
    !actorIds.has(actor)
  ) {
    throw new TurnError("日常委托需包含简短标题、说明与1至3个可执行步骤");
  }
  const steps = raw.steps.map((step, i) => {
    const cap = capabilities.find((c) => c.type === step.type && c.target === step.target);
    if (!cap || !bounded(step.label, 120)) {
      throw new TurnError("日常委托引用了不存在的动作或目标");
    }
    return {
      id: "step_" + (i + 1),
      label: step.label.trim(),
      performed_by: ["player"],
      depends_on: i ? ["step_" + i] : [],
      action: step.type,
      target: step.target,
      location: cap.location,
    };
  });
  if (new Set(steps.map((s) => s.action + ":" + s.target)).size !== steps.length) {
    throw new TurnError("日常委托步骤不能重复同一目标动作");
  }
  return {
    id,
    owner: actor,
    assignee: "player",
    title: raw.title.trim(),
    description: raw.description.trim(),
    dynamic: true,
    enabled_on_start: true,
    effect_class: "ordinary",
    steps,
    reward: {
      kind: "relationship_experience",
      summary: "保留本次实际共同完成的岛上日常经历。",
    },
  };
}

export class DailyLifeAgent {
  constructor(engine, provider, catalog) {
    this.engine = engine;
    this.provider = provider;
    this.catalog = catalog;
    this.inflightPulse = new Map();
    this.inflightPhone = new Map();
  }

  metActorSet(w, clientMetActors = []) {
    const met = new Set();
    for (const id of w.firstDay?.greeted || []) {
      if (this.catalog.actors.has(id)) met.add(id);
    }
    if (w.firstDay && w.firstDay.phase !== "Live" && w.firstDay.phase !== "Arrival") {
      met.add("z");
    }
    for (const e of this.engine.records(w, "event")) {
      if (
        e.kind === "claim" &&
        ["private_player_chat", "face_to_face", "phone_private_chat"].includes(e.channel)
      ) {
        if (e.speaker === "player" && this.catalog.actors.has(e.recipient)) met.add(e.recipient);
        if (e.recipient === "player" && this.catalog.actors.has(e.speaker)) met.add(e.speaker);
      }
    }
    if (Array.isArray(clientMetActors)) {
      for (const id of clientMetActors) {
        if (this.catalog.actors.has(id)) met.add(id);
      }
    }
    return met;
  }

  applySchedulePositions(worldId) {
    const w = this.engine.world(worldId);
    if (!isDailyMode(w)) return w;
    const daily = ensureDailyState(w);
    for (const [actorId, actor] of Object.entries(w.actors)) {
      if (actor.pending_action || w.focus?.actor === actorId) continue;
      const override = daily.overrides?.[actorId];
      if (override && override.day === w.day && override.period === w.period && this.catalog.map.places[override.locationId]) {
        actor.scene = override.locationId;
        continue;
      }
      const slot = scheduledSlot(actorId, w.period);
      if (slot && this.catalog.map.places[slot.locationId]) {
        actor.scene = slot.locationId;
      }
    }
    this.engine.save(w);
    return w;
  }

  onClockSync(worldId, prevDay, prevPeriod) {
    const w = this.engine.world(worldId);
    ensureDailyState(w);
    this.engine.save(w);
    if (isDailyMode(w)) {
      return this.applySchedulePositions(worldId);
    }
    return this.engine.world(worldId);
  }

  scoreTriggeredActors(w, metSet) {
    const tasks = this.engine.tasks.list(w.worldId);
    const events = this.engine.records(w, "event");
    const candidates = [];
    for (const actorId of this.catalog.actors.keys()) {
      const actor = w.actors[actorId];
      if (!actor || actor.pending_action || w.focus?.actor === actorId) continue;
      const inspected = this.engine.memory.inspect(w, actorId);
      const commitments = inspected.memories.filter((m) => m.commitmentStatus === "pending");
      const activeTasks = tasks.filter(
        (t) => t.owner === actorId && ["active", "offered"].includes(t.status),
      );
      const recentChat = events.filter(
        (e) =>
          e.hour >= w.hour - 24 &&
          e.visible?.includes(actorId) &&
          e.visible?.includes("player") &&
          e.kind === "claim",
      );
      let score = 0;
      const reasons = [];
      if (commitments.length > 0) {
        score += 4;
        reasons.push("存在未兑现的约定：" + commitments[0].content);
      }
      if (activeTasks.length > 0) {
        score += 3;
        reasons.push("存在进行中或待回应的委托：" + activeTasks[0].title);
      }
      if (recentChat.length > 0) {
        score += 2;
        reasons.push("最近一天内与玩家有过交流");
      }
      if (actorId === "z" && w.period === 0 && w.day >= 2 && metSet.has("z")) {
        score += 2;
        reasons.push("新的一天早晨，作为岛上主播与朋友留意今天的安排");
      }
      if (score > 0) {
        candidates.push({
          actorId,
          score,
          reasons,
          commitments: commitments.slice(0, 2).map((m) => m.content),
          activeTasks: activeTasks.slice(0, 2).map((t) => ({ id: t.id, title: t.title, status: t.status })),
          recentChat: recentChat.slice(-3).map((e) => ({ speaker: e.speaker, text: e.text })),
        });
      }
    }
    return candidates.sort((a, b) => b.score - a.score).slice(0, 2);
  }

  selectForcedActors(w, metSet, baseTriggered, playerPlace) {
    const daily = ensureDailyState(w);
    const chosen = new Map();
    for (const item of baseTriggered) {
      const actor = w.actors[item.actorId];
      const anchor = ANCHOR_MAP.get(actor?.scene) || scheduledSlot(item.actorId, w.period);
      chosen.set(item.actorId, {
        ...item,
        coLocatedWithPlayer: Boolean(playerPlace && anchor?.place === playerPlace),
      });
    }

    const allIds = [...this.catalog.actors.keys()];
    const eligible = allIds.filter((actorId) => {
      const actor = w.actors[actorId];
      return actor && !actor.pending_action && w.focus?.actor !== actorId;
    });

    // 1. Prefer 1 co-located actor in the player's current scene so on-sight approach is immediately observable
    if (playerPlace && ![...chosen.values()].some((c) => c.coLocatedWithPlayer) && chosen.size < 2) {
      const coLocated = eligible.find((actorId) => {
        if (chosen.has(actorId)) return false;
        const actor = w.actors[actorId];
        const anchor = ANCHOR_MAP.get(actor?.scene) || scheduledSlot(actorId, w.period);
        return anchor?.place === playerPlace;
      });
      if (coLocated) {
        chosen.set(coLocated, {
          actorId: coLocated,
          score: 5,
          coLocatedWithPlayer: true,
          reasons: [`玩家当前正身处同一场景（${playerPlace}），可结合当下正在做的事主动上前寒暄搭话`],
          commitments: [],
          activeTasks: [],
          recentChat: [],
        });
      }
    }

    // 2. Fill up to 2 actors rotating across met islanders so every Force Pulse click tests fresh AI life & outreach
    const pool = eligible.filter((id) => metSet.has(id));
    const fallbackPool = pool.length > 0 ? pool : eligible;
    if (fallbackPool.length > 0) {
      let cursor = daily.forceCursor % fallbackPool.length;
      for (let step = 0; step < fallbackPool.length && chosen.size < 2; step++) {
        const pick = fallbackPool[(cursor + step) % fallbackPool.length];
        if (chosen.has(pick)) continue;
        const actor = w.actors[pick];
        const anchor = ANCHOR_MAP.get(actor?.scene) || scheduledSlot(pick, w.period);
        const coLocated = Boolean(playerPlace && anchor?.place === playerPlace);
        chosen.set(pick, {
          actorId: pick,
          score: 3,
          coLocatedWithPlayer: coLocated,
          reasons: [
            coLocated
              ? `在${playerPlace}偶遇玩家，结合手头工作或海岛日常主动打招呼`
              : "岛上新时段日常动态，可向熟识的玩家发一条自然的近况分享或顺路邀约消息，或临时去岛上另一处转转",
          ],
          commitments: [],
          activeTasks: [],
          recentChat: [],
        });
      }
      daily.forceCursor = (daily.forceCursor + 1) % Math.max(1, fallbackPool.length);
      this.engine.save(w);
    }

    return [...chosen.values()].slice(0, 2);
  }

  async generateJson(system, input, maxTokens = 550) {
    if (!this.provider.publicConfig().configured) throw new TurnError("尚未配置模型");
    let lastErr;
    for (let attempt = 0; attempt < 2; attempt++) {
      try {
        const request = this.provider.request(
          [
            { role: "system", content: system },
            { role: "user", content: JSON.stringify(input) },
          ],
          { json: true, maxTokens },
        );
        const response = await this.provider.call(request, { signal: AbortSignal.timeout(20000) });
        if (response.finishReason && !["stop", "completed"].includes(response.finishReason)) {
          throw new TurnError("模型输出未完成");
        }
        return parseObject(response.text);
      } catch (err) {
        lastErr = err;
      }
    }
    throw lastErr || new TurnError("模型生成失败");
  }

  ensureIndoorMeeting(worldId) {
    const w = this.engine.world(worldId);
    if (!isDailyMode(w)) return null;
    const daily = ensureDailyState(w);
    const INDOOR_MEETINGS = [
      // Morning (0)
      [
        { visitor: "zhou_bobo", host: "xiaoxiaoqing", roomPlace: "FlowerShop", locationId: "flower_shop", x: 1.4, reason: "上午顺路来花店和晴野低声核对岛上照片与来客近况" },
        { visitor: "zhou_bobo", host: "axing", roomPlace: "ResearchInterior", locationId: "axing_lab", x: 1.5, reason: "上午上山到研究所和阿星核对昨晚信号与设备记录" },
      ],
      // Afternoon (1)
      [
        { visitor: "zhou_bobo", host: "liting", roomPlace: "Cafe", locationId: "cafe", x: 0.8, reason: "午后歇业片刻来咖啡店与李庭低声谈岛上风声" },
      ],
      // Evening (2)
      [
        { visitor: "zhou_bobo", host: "xiaoxiaoqing", roomPlace: "FlowerShop", locationId: "flower_shop", x: -1.6, reason: "傍晚来花店嘱咐晴野少向外人提起旧相册" },
        { visitor: "zhengyi", host: "linxu", roomPlace: "BarInterior", locationId: "sea_breeze_bar", x: 1.5, reason: "傍晚执勤间隙去海风酒吧和留洋低声碰头" },
      ],
      // Night (3)
      [
        { visitor: "zhou_bobo", host: "axing", roomPlace: "ResearchInterior", locationId: "axing_lab", x: 1.5, reason: "入夜后上山到研究所与阿星检查设备并低声商议" },
      ],
    ];
    const pool = INDOOR_MEETINGS[Math.max(0, Math.min(3, w.period))] || [];
    if (!pool.length) return null;
    const candidate = pool[w.day % pool.length];
    const visitor = w.actors[candidate.visitor];
    const host = w.actors[candidate.host];
    if (!visitor || !host || visitor.pending_action || host.pending_action) return null;
    if (w.focus?.actor === candidate.visitor || w.focus?.actor === candidate.host) return null;
    // Skip if visitor already has an override for this slot or host is no longer in that indoor room
    const existingVisitorOv = daily.overrides?.[candidate.visitor];
    if (existingVisitorOv && existingVisitorOv.day === w.day && existingVisitorOv.period === w.period) return null;
    const hostOv = daily.overrides?.[candidate.host];
    const hostPlace =
      hostOv && hostOv.day === w.day && hostOv.period === w.period
        ? hostOv.place
        : scheduledSlot(candidate.host, w.period)?.place;
    if (hostPlace !== candidate.roomPlace) return null;
    if (!this.catalog.map.places[candidate.locationId]) return null;

    daily.overrides[candidate.visitor] = {
      day: w.day,
      period: w.period,
      locationId: candidate.locationId,
      place: candidate.roomPlace,
      x: candidate.x,
      reason: candidate.reason,
      meeting: true,
    };
    visitor.scene = candidate.locationId;
    visitor.agenda = { summary: candidate.reason, updatedHour: w.hour };
    this.engine.save(w);
    return {
      roomPlace: candidate.roomPlace,
      locationId: candidate.locationId,
      actors: [candidate.host, candidate.visitor],
    };
  }

  async pulse(worldId, runId, requestId, options = {}) {
    const w0 = this.engine.world(worldId);
    if (!w0.active || w0.runId !== runId) throw new TurnError("请求属于已取消的时间线");
    if (!isDailyMode(w0)) {
      return {
        pulsed: false,
        pulseSummary: { forced: Boolean(options.force), updatedActors: [], movedActors: [], messagedActors: [], approachActors: [] },
        daily: w0.daily || null,
      };
    }
    this.applySchedulePositions(worldId);
    const w = this.engine.world(worldId);
    const daily = ensureDailyState(w);
    const pulseKey = `${w.day}:${w.period}`;
    if (daily.pulsedKey === pulseKey && !options.force) {
      return {
        pulsed: false,
        pulseSummary: { forced: false, updatedActors: [], movedActors: [], messagedActors: [], approachActors: [] },
        daily,
      };
    }
    const lockKey = `${worldId}:${runId}:${pulseKey}`;
    if (!options.force && this.inflightPulse.has(lockKey)) return this.inflightPulse.get(lockKey);
    if (options.force && this.inflightPulse.has(lockKey)) {
      await this.inflightPulse.get(lockKey).catch(() => {});
    }

    const runKey = options.force ? `${lockKey}:force:${requestId || randomUUID()}` : lockKey;
    const task = (async () => {
      const currentStart = this.engine.world(worldId);
      const metSet = this.metActorSet(currentStart, options.metActors);
      const baseTriggered = this.scoreTriggeredActors(currentStart, metSet);
      const triggered = options.force
        ? this.selectForcedActors(currentStart, metSet, baseTriggered, options.place || "")
        : baseTriggered;

      if (!triggered.length || !this.provider.publicConfig().configured) {
        if (options.force && !this.provider.publicConfig().configured) {
          throw new TurnError("角色模型尚未配置，无法执行强制脉冲");
        }
        const latest = this.engine.world(worldId);
        const state = ensureDailyState(latest);
        state.pulsedKey = pulseKey;
        this.engine.save(latest);
        this.ensureIndoorMeeting(worldId);
        const syncedState = ensureDailyState(this.engine.world(worldId));
        return {
          pulsed: true,
          pulseSummary: { forced: Boolean(options.force), updatedActors: [], movedActors: [], messagedActors: [], approachActors: [] },
          daily: syncedState,
        };
      }

      const allowedLocations = [...ANCHOR_MAP.values()]
        .filter((a) => this.catalog.map.places[a.id])
        .map((a) => ({
          id: a.id,
          name: this.catalog.place(a.id).name,
          scene: a.place,
        }));

      const updatedActors = [];
      const movedActors = [];
      const messagedActors = [];
      const approachActors = [];
      const errors = [];

      // Prepare and execute triggered actor LLM calls in parallel, then apply
      // state updates deterministically in ranked order to preserve phone caps
      // and timeline invariants.
      const snapshotAtStart = this.engine.world(worldId);
      const stateAtStart = ensureDailyState(snapshotAtStart);
      const prepared = triggered.map((item) => {
        const actorId = item.actorId;
        const slot = scheduledSlot(actorId, snapshotAtStart.period);
        const coLocated = Boolean(item.coLocatedWithPlayer);
        const canSendPhone = options.force
          ? metSet.has(actorId)
          : metSet.has(actorId) && stateAtStart.sentPhoneCount < 2 && !stateAtStart.sentActors.includes(actorId);

        const basePrompt =
          this.catalog.compactPrompt(actorId) +
          "\n现在是岛上的新时段，请根据你的人设、默认作息、与玩家的真实过往记忆和未完事项，决定本时段的自主安排与是否触达玩家。" +
          "\n严格遵守防幻觉边界：只依据给定的commitments、activeTasks、recentChat与当前作息场景，绝不捏造未发生的过往事件或虚构道具。";

        const modeInstruction = options.force
          ? "\n【当前为主动生活脉冲】：请基于你此刻在岛上的真实工作/生活状态，至少做出一项鲜活反应：" +
            "\n- 若 coLocatedWithPlayer 为 true（玩家正与你在同一场景）：请将 approach_player 设为 true，并给出自然口语化的 opening_line（不超过60字，无动作旁白），override_location 保持 null。" +
            "\n- 若 coLocatedWithPlayer 为 false 且 canSendPhone 为 true：请填写一条符合你性格与当下时段生活的 phone_message:{title,text}（title不超过14字，text为纯口语消息不超过100字，分享此刻小岛日常或邀玩家顺路来坐坐）；若你想顺路换个地方透气或办事，也可从 allowedLocations 中选一个 id 填入 override_location（否则填 null）。" +
            "\n输出JSON：{override_location, reason, approach_player, opening_line, phone_message}。"
          : "\n若无需改变默认作息地点，override_location填null；若因约定、巡检、散步或找人需要临时换去另一处合法地点，从allowedLocations中选择其id填入override_location。" +
            "\n若本时段如果遇到玩家想主动走上前搭话，将approach_player设为true并给出简短自然的纯台词opening_line（不超过60字，无动作旁白）；否则approach_player设为false，opening_line填空字符串。" +
            "\n仅当canSendPhone为true，且你确实有自然的理由（如未完约定、委托跟进、昨日回响或邀约某处见面）想给玩家发一条手机消息时，填写phone_message:{title,text}（text为纯口语消息不超过120字）；否则phone_message填null。" +
            "\n输出JSON：{override_location, reason, approach_player, opening_line, phone_message}。";

        return {
          item,
          actorId,
          slot,
          system: basePrompt + modeInstruction,
          input: {
            day: snapshotAtStart.day,
            period: PERIOD_LABELS[snapshotAtStart.period] || "上午",
            coLocatedWithPlayer: coLocated,
            scheduled: slot
              ? {
                  locationId: slot.locationId,
                  placeName: this.catalog.place(slot.locationId).name,
                  activity: slot.activity,
                }
              : null,
            triggers: item.reasons,
            commitments: item.commitments,
            activeTasks: item.activeTasks,
            recentChat: item.recentChat,
            canSendPhone,
            allowedLocations,
          },
        };
      });

      const settled = await Promise.allSettled(
        prepared.map((entry) => this.generateJson(entry.system, entry.input, 400)),
      );

      for (let i = 0; i < prepared.length; i++) {
        const outcome = settled[i];
        if (outcome.status === "rejected") {
          errors.push(outcome.reason?.message || String(outcome.reason));
          continue;
        }
        const decision = outcome.value;
        const { actorId, slot } = prepared[i];

        const afterWorld = this.engine.world(worldId);
        if (!afterWorld.active || afterWorld.runId !== runId || afterWorld.day !== w.day || afterWorld.period !== w.period) {
          break;
        }
        const dailyAfter = ensureDailyState(afterWorld);
        const actor = afterWorld.actors[actorId];
        if (!actor || actor.pending_action || afterWorld.focus?.actor === actorId) continue;

        const reason = bounded(decision?.reason, 160) ? decision.reason.trim() : "";
        if (
          typeof decision?.override_location === "string" &&
          ANCHOR_MAP.has(decision.override_location) &&
          this.catalog.map.places[decision.override_location] &&
          decision.override_location !== slot?.locationId
        ) {
          const anchor = ANCHOR_MAP.get(decision.override_location);
          const placeName = this.catalog.place(anchor.id).name;
          dailyAfter.overrides[actorId] = {
            day: afterWorld.day,
            period: afterWorld.period,
            locationId: anchor.id,
            place: anchor.place,
            x: anchor.x,
            reason: reason || "临时调整今日去向",
          };
          actor.scene = anchor.id;
          actor.agenda = {
            summary: reason || "前往" + placeName,
            updatedHour: afterWorld.hour,
          };
          movedActors.push({ actorId, place: anchor.place, locationId: anchor.id, placeName, reason: dailyAfter.overrides[actorId].reason });
        }

        if (decision?.approach_player === true && bounded(decision.opening_line, 120)) {
          const approachSuffix = options.force ? "_" + Date.now().toString(36) : "";
          dailyAfter.approaches[actorId] = {
            id: `approach_${afterWorld.day}_${afterWorld.period}_${actorId}${approachSuffix}`,
            actorId,
            day: afterWorld.day,
            period: afterWorld.period,
            text: decision.opening_line.trim(),
            consumed: false,
          };
          approachActors.push({ actorId, text: decision.opening_line.trim() });
        }

        const canStillSendPhone = options.force
          ? metSet.has(actorId)
          : metSet.has(actorId) && dailyAfter.sentPhoneCount < 2 && !dailyAfter.sentActors.includes(actorId);
        if (
          canStillSendPhone &&
          decision?.phone_message &&
          typeof decision.phone_message === "object" &&
          bounded(decision.phone_message.text, 220)
        ) {
          const msgText = decision.phone_message.text.trim();
          const msgTitle = bounded(decision.phone_message.title, 40)
            ? decision.phone_message.title.trim()
            : this.catalog.actor(actorId).name + "的来信";
          const uniqueSuffix = options.force
            ? "_" + String(requestId || randomUUID()).replace(/[^a-zA-Z0-9]/g, "").slice(0, 8) + "_" + Date.now().toString(36)
            : "";
          const msgId = `outreach_${worldId}_d${afterWorld.day}_p${afterWorld.period}_${actorId}${uniqueSuffix}`;
          const conversationId = `phone_${worldId}_${actorId}`;
          this.engine.save(afterWorld);
          this.engine.addEvent(worldId, {
            id: msgId,
            text: msgText,
            kind: "claim",
            speaker: actorId,
            recipient: "player",
            visible: [actorId, "player"],
            disclose_to: [actorId, "player"],
            channel: "phone_private_chat",
            conversationId,
            location: actor.scene,
          });
          const refreshed = this.engine.world(worldId);
          const refreshedDaily = ensureDailyState(refreshed);
          if (!options.force) {
            refreshedDaily.sentPhoneCount++;
            if (!refreshedDaily.sentActors.includes(actorId)) refreshedDaily.sentActors.push(actorId);
          }
          refreshedDaily.outreach.push({
            id: msgId,
            actorId,
            title: msgTitle,
            text: msgText,
            day: refreshed.day,
            period: refreshed.period,
            locationId: refreshed.actors[actorId].scene,
          });
          if (refreshedDaily.outreach.length > 64) {
            refreshedDaily.outreach = refreshedDaily.outreach.slice(-64);
          }
          this.engine.save(refreshed);
          messagedActors.push({ actorId, title: msgTitle, text: msgText });
        } else {
          this.engine.save(afterWorld);
        }
        updatedActors.push(actorId);
      }

      if (triggered.length > 0 && updatedActors.length === 0 && errors.length > 0) {
        throw new TurnError("AI 脉冲生成失败：" + errors[0]);
      }

      const finalWorld = this.engine.world(worldId);
      const finalDaily = ensureDailyState(finalWorld);
      finalDaily.pulsedKey = pulseKey;
      this.engine.save(finalWorld);
      this.ensureIndoorMeeting(worldId);
      const syncedDaily = ensureDailyState(this.engine.world(worldId));
      return {
        pulsed: true,
        pulseSummary: { forced: Boolean(options.force), updatedActors, movedActors, messagedActors, approachActors },
        daily: syncedDaily,
      };
    })().finally(() => this.inflightPulse.delete(runKey));

    this.inflightPulse.set(runKey, task);
    return task;
  }

  consumeApproach(worldId, actorId, day, period) {
    const w = this.engine.world(worldId);
    this.catalog.actor(actorId);
    const daily = ensureDailyState(w);
    const entry = daily.approaches?.[actorId];
    if (entry && entry.day === day && entry.period === period) {
      entry.consumed = true;
      this.engine.save(w);
      return { consumed: true, entry };
    }
    return { consumed: false, entry: null };
  }

  async phoneReply(p) {
    const worldId = p.worldId;
    const actorId = p.actorId;
    const requestId = p.requestId;
    const text = typeof p.text === "string" ? p.text.trim() : "";
    if (!bounded(requestId, 120)) throw new TurnError("手机消息缺少请求标识");
    if (!this.catalog.actors.has(actorId)) throw new TurnError("未知收信角色");
    if (!bounded(text, 1000)) throw new TurnError("手机消息内容无效");

    const w0 = this.engine.world(worldId);
    if (!w0.active || w0.runId !== p.runId) throw new TurnError("请求属于已取消的时间线");
    const daily0 = ensureDailyState(w0);
    if (daily0.phoneReplies?.[requestId]) {
      return daily0.phoneReplies[requestId];
    }

    const metSet = this.metActorSet(w0, p.metActors);
    if (!metSet.has(actorId)) {
      throw new TurnError("尚未与该岛民相识，暂时无法发送手机私聊");
    }

    const lockKey = `${worldId}:${actorId}`;
    const prev = this.inflightPhone.get(lockKey);
    const work = (async () => {
      if (prev) await prev.catch(() => {});
      const w = this.engine.world(worldId);
      if (!w.active || w.runId !== p.runId) throw new TurnError("请求属于已取消的时间线");
      const daily = ensureDailyState(w);
      if (daily.phoneReplies?.[requestId]) return daily.phoneReplies[requestId];

      const conversationId = `phone_${worldId}_${actorId}`;
      const selected = this.engine.memory.select(w, actorId, text, 8);
      const facts = this.engine.memory.facts(w, actorId).slice(-8);
      const recent = this.engine.records(w, "event")
        .filter((e) => e.visible?.includes(actorId) && e.visible?.includes("player") && e.kind === "claim")
        .slice(-8)
        .map((e) => ({ speaker: e.speaker, channel: e.channel, text: e.text }));

      const replyObj = await this.generateJson(
        this.catalog.compactPrompt(actorId) +
          "\n玩家刚刚通过手机给你发来一条私聊消息。请以你的真实性格、当前所在位置和你们的实际过往记忆，用手机聊天的自然口吻回复。" +
          "\n注意：这是手机消息，只输出纯文字回复（不超过140字），不要夹带动作描写、括号旁白或未核实的承诺完成声明。" +
          "\n输出JSON：{reply}。",
        {
          day: w.day,
          period: PERIOD_LABELS[w.period] || "上午",
          currentLocation: this.catalog.place(w.actors[actorId].scene).name,
          playerName: p.playerName || "朋友",
          playerMessage: text,
          recalledMemories: selected.selected.map((m) => ({ summary: m.summary, kind: m.kind })),
          knownFacts: facts.map((f) => f.summary),
          recentMessages: recent,
        },
        280,
      );

      const replyText = bounded(replyObj?.reply, 500) ? replyObj.reply.trim() : "";
      if (!replyText) throw new TurnError("手机回复生成为空");

      const current = this.engine.world(worldId);
      if (!current.active || current.runId !== p.runId) throw new TurnError("请求属于已取消的时间线");

      const playerEventId = `phone_in_${requestId}`;
      const actorEventId = `phone_out_${requestId}`;
      this.engine.addEvent(worldId, {
        id: playerEventId,
        text,
        kind: "claim",
        speaker: "player",
        recipient: actorId,
        visible: [actorId, "player"],
        disclose_to: [actorId, "player"],
        channel: "phone_private_chat",
        conversationId,
        location: p.place || "",
      });
      this.engine.addEvent(worldId, {
        id: actorEventId,
        text: replyText,
        kind: "claim",
        speaker: actorId,
        recipient: "player",
        visible: [actorId, "player"],
        disclose_to: [actorId, "player"],
        channel: "phone_private_chat",
        conversationId,
        location: this.engine.world(worldId).actors[actorId].scene,
      });

      const savedWorld = this.engine.world(worldId);
      const savedDaily = ensureDailyState(savedWorld);
      const payload = {
        phoneReply: {
          requestId,
          worldId,
          actorId,
          text: replyText,
        },
      };
      savedDaily.phoneReplies[requestId] = payload;
      for (const oldKey of Object.keys(savedDaily.phoneReplies).slice(0, -32)) {
        delete savedDaily.phoneReplies[oldKey];
      }
      this.engine.save(savedWorld);
      return payload;
    })();

    this.inflightPhone.set(lockKey, work);
    try {
      return await work;
    } finally {
      if (this.inflightPhone.get(lockKey) === work) this.inflightPhone.delete(lockKey);
    }
  }

  async prepareDailyTask(worldId, actor, conversation, sceneId = "") {
    const w = this.engine.world(worldId);
    if (!isDailyMode(w) || !this.catalog.actors.has(actor) || !this.provider.publicConfig().configured) return;
    const allTasks = this.engine.tasks.list(worldId);
    if (allTasks.some((t) => t.id.startsWith("daily_") && ["offered", "active"].includes(t.status))) return;
    if (allTasks.some((t) => t.owner === actor && ["offered", "active", "available"].includes(t.status) && t.dynamic)) return;

    const latestPlayer = this.engine
      .records(w, "event")
      .filter((e) => e.conversationId === conversation && e.speaker === "player" && e.recipient === actor)
      .at(-1);
    if (!latestPlayer || !/帮忙|委托|有事|做什么|需要我|搭把手|一起做|小事|跑腿|安排/.test(latestPlayer.text)) {
      return;
    }

    const daily = ensureDailyState(w);
    const triggerKey = `${w.day}:${actor}:${conversation}`;
    if (daily.taskTriggers.includes(triggerKey)) return;

    const capabilities = [
      ...[...this.catalog.actors.keys()]
        .filter((id) => id !== actor)
        .map((id) => ({
          type: "talk_to",
          target: id,
          location: w.actors[id]?.scene || this.catalog.actor(id).default_location,
          name: "与" + this.catalog.actor(id).name + "当面交谈一轮",
        })),
      ...DAILY_SPOTS.map((s) => ({
        type: "inspect_spot",
        target: s.id,
        location: s.location,
        name: `${s.label}（${s.place}）`,
      })),
      ...[...ANCHOR_MAP.values()]
        .filter((a) => DAILY_PLACES.has(a.place))
        .map((a) => ({
          type: "take_photo",
          target: a.place,
          location: a.id,
          name: `在${this.catalog.place(a.id).name}（${a.place}）按P拍一张实景照片`,
        })),
      ...[...ANCHOR_MAP.values()]
        .filter((a) => DAILY_PLACES.has(a.place) && a.place !== sceneId)
        .map((a) => ({
          type: "visit_place",
          target: a.place,
          location: a.id,
          name: `亲自前往${this.catalog.place(a.id).name}（${a.place}）`,
        })),
    ];

    const run = w.runId;
    let proposal;
    try {
      proposal = await this.generateJson(
        this.catalog.compactPrompt(actor) +
          "\n玩家正在问你有没有需要帮忙或一起做的岛上日常小事。请结合你的职业、当前时段与记忆，现场设计一项1至3步的小委托。" +
          "\n只允许使用capabilities中列出的(type, target)组合！不要捏造不存在的物品、修理或离岛承诺。" +
          "\n输出JSON：{title, description, steps:[{type, target, label}]}。这只是供你下一句台词选择offer_task的候选。",
        {
          day: w.day,
          period: PERIOD_LABELS[w.period] || "上午",
          playerLine: latestPlayer.text,
          capabilities,
          recent: this.engine.memory.history(w, actor, conversation, 6),
        },
        420,
      );
    } catch {
      return;
    }

    let task;
    try {
      task = validateDailyTask(
        proposal,
        actor,
        capabilities,
        "daily_" + randomUUID().replaceAll("-", ""),
        new Set(this.catalog.actors.keys()),
      );
    } catch {
      return;
    }

    const current = this.engine.world(worldId);
    if (!current.active || current.runId !== run || current.focus?.actor !== actor) return;
    if (this.engine.tasks.list(worldId).some((t) => t.id.startsWith("daily_") && ["offered", "active"].includes(t.status))) {
      return;
    }
    this.engine.tasks.register(worldId, task);
    const updatedDaily = ensureDailyState(current);
    updatedDaily.taskTriggers = [...updatedDaily.taskTriggers, triggerKey].slice(-64);
    this.engine.save(current);
  }
}
