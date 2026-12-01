#if (UNITY_EDITOR || DEVELOPMENT_BUILD || SEABREEZE_QUICK_VERIFY) && !SEABREEZE_DISABLE_QUICK_VERIFY
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Seabreeze.QuickVerify
{
    /// <summary>
    /// Self-contained, zero-invasive QA/Debug controller.
    /// Deleting Assets/Seabreeze/Plugins/QuickVerify/ (or disabling via menu) leaves core code 100% untouched.
    /// </summary>
    [DefaultExecutionOrder(950)]
    public sealed class QuickVerifyController : MonoBehaviour
    {
        public static QuickVerifyController Instance { get; private set; }

        static readonly string[] AllEightActors =
        {
            "z", "liyuan", "liting", "axing", "zhengyi", "xiaoxiaoqing", "linxu", "zhou_bobo"
        };

        bool busy, pulseBusy, bootPresetApplied;
        float pulseStartedAt;
        float speedMultiplier = 1f;
        public bool IsBusy => busy;
        public bool IsPulseBusy => pulseBusy && (Time.unscaledTime - pulseStartedAt) < 52f;
        public float SpeedMultiplier => speedMultiplier;
        public string LastActionStatus { get; private set; } = "就绪 · 点击右上角胶囊或按 Ctrl+K / F9 展开收起";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoMount()
        {
            if (QuickVerifySettings.IsBlockedByCommandLine || Instance != null) return;
            var host = new GameObject("[QuickVerify Plugin]");
            DontDestroyOnLoad(host);
            host.AddComponent<QuickVerifyController>();
            host.AddComponent<QuickVerifyOverlay>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        void OnEnable()
        {
            if (Instance == null) Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
                if (Time.timeScale > 1.01f) Time.timeScale = 1f;
            }
        }

        void Update()
        {
            if (!QuickVerifySettings.Enabled)
            {
                if (speedMultiplier > 1.01f) SetSpeed(1f);
                return;
            }

            if (!bootPresetApplied && QuickVerifySettings.BootPreset != QuickVerifyBootPreset.None)
            {
                var session = GameSession.Instance;
                if (session != null && session.IsReady && !busy)
                {
                    // Never bypass team login screen if user has not signed in yet.
                    bool waitingLogin = FindFirstObjectByType<CloudLoginView>() != null && FindFirstObjectByType<StartPageView>() == null;
                    if (!waitingLogin)
                    {
                        bootPresetApplied = true;
                        if (QuickVerifySettings.BootPreset == QuickVerifyBootPreset.Day2Morning)
                            JumpToDailyDay(2, TimePeriod.Morning, PlaceId.Street, true);
                        else if (QuickVerifySettings.BootPreset == QuickVerifyBootPreset.Day2NightLive)
                            JumpToDailyDay(2, TimePeriod.Night, PlaceId.Street, true);
                    }
                }
            }

            // Keep timeScale acceleration active during normal gameplay without overriding pause=0 overlays.
            var gs = GameSession.Instance;
            if (speedMultiplier > 1.01f && gs != null && !gs.IsAtTitle &&
                !(GameUI.Instance?.HasOverlay ?? false) && !(GameUI.Instance?.IsOverlayTransitioning ?? false) &&
                !(gs.FirstDay?.FilmActive ?? false) && Time.timeScale > 0.05f &&
                !Mathf.Approximately(Time.timeScale, speedMultiplier))
            {
                Time.timeScale = speedMultiplier;
            }
        }

        public void SetSpeed(float multiplier)
        {
            speedMultiplier = Mathf.Clamp(multiplier, 1f, 6f);
            var gs = GameSession.Instance;
            if (gs != null && !gs.IsAtTitle && Time.timeScale > 0.05f)
                Time.timeScale = speedMultiplier;
            SetStatus($"运行倍速已设为 {speedMultiplier:0.#}x");
        }

        string ResolveActivePlayerName()
        {
            var s = GameSession.Instance?.State;
            if (s != null && !string.IsNullOrWhiteSpace(s.playerName))
                return PlayerIdentity.Normalize(s.playerName);
            if (!string.IsNullOrWhiteSpace(PlayerIdentity.PendingName))
                return PlayerIdentity.Normalize(PlayerIdentity.PendingName);
            return QuickVerifySettings.DefaultPlayerName;
        }

        static bool IsWaitingForCloudLogin()
        {
            return FindFirstObjectByType<CloudLoginView>() != null && FindFirstObjectByType<StartPageView>() == null;
        }

        void PopulateCompletedOnboarding(SaveData data, bool meetAllEight = true)
        {
            var fd = FirstDayState.NewJourney();
            fd.phase = FirstDayPhase.Complete;
            fd.introSeen = true;
            fd.arrivalFilmSeen = true;
            fd.invitationAccepted = true;
            fd.openingStarted = true;
            fd.harborOpened = true;
            fd.harborReady = true;
            fd.announced = true;
            fd.greeted = FirstDayDirector.FirstDayCast.ToList();
            fd.stageVersion = 12;
            fd.Sanitize();
            data.firstDay = fd;

            if (data.phone == null) data.phone = new PhoneSaveState();
            var targets = meetAllEight ? AllEightActors : FirstDayDirector.FirstDayCast;
            foreach (string id in targets)
            {
                var actor = SevenCharacterCatalog.Find(id);
                if (actor == null) continue;
                if (!data.phone.metPeople.Any(m => m.actorId == id))
                {
                    data.phone.metPeople.Add(new PhoneMetPerson
                    {
                        actorId = id,
                        day = 1,
                        period = (int)TimePeriod.Afternoon,
                        place = nameof(PlaceId.Square),
                        source = "首日相识"
                    });
                }
                string memId = "met_" + id;
                if (!data.phone.memories.Any(m => m.id == memId))
                {
                    data.phone.memories.Add(new PhoneSavedMemory
                    {
                        id = memId,
                        title = "与" + actor.displayName + "相识",
                        text = "在月亮岛认识了" + actor.displayName + "，随时可以当面或通过手机联系。",
                        place = nameof(PlaceId.Square),
                        day = 1,
                        period = (int)TimePeriod.Afternoon,
                        actorIds = new[] { id },
                        sourceId = "qv_seed_" + id
                    });
                }
            }
        }

        /// <summary>
        /// Jump to any Day >= 2 and Period.
        /// If already in Day 2+ and target time is >= current time and forceFreshTimeline is false,
        /// preserves 100% of current NPC memories, tasks, and chat history!
        /// Otherwise creates a clean completed-onboarding timeline so MemoryLab never rejects future timestamps.
        /// </summary>
        public void JumpToDailyDay(int targetDay, TimePeriod targetPeriod, PlaceId? destination = null, bool forceFreshTimeline = false)
        {
            if (busy) return;
            targetDay = Mathf.Max(2, targetDay);
            var session = GameSession.Instance;
            if (session == null || !session.IsReady) { SetStatus("GameSession 尚未初始化"); return; }
            if (IsWaitingForCloudLogin()) { SetStatus("请先完成团队账号登录，再执行跳关"); return; }

            int currentLogical = session.State != null ? session.State.day * 10 + session.State.period : 0;
            int targetLogical = targetDay * 10 + (int)targetPeriod;
            bool canKeepMemories = !forceFreshTimeline && !session.IsAtTitle && session.Memory != null &&
                session.State != null && !(session.FirstDay?.Active ?? false) && targetLogical >= currentLogical;

            if (canKeepMemories)
            {
                StartCoroutine(AdvanceKeepingMemoriesRoutine(targetDay, targetPeriod, destination));
                return;
            }

            PlaceId targetPlace = destination ?? (session.IsAtTitle ? PlaceId.Street : session.CurrentPlace);
            if (targetPlace == PlaceId.PlayerHome && targetPeriod != TimePeriod.Morning) targetPlace = PlaceId.Street;

            var next = new SaveData
            {
                started = true,
                day = targetDay,
                period = (int)targetPeriod,
                restActionDay = targetDay,
                restActions = targetPeriod == TimePeriod.Night ? 4 : (int)targetPeriod,
                playerName = ResolveActivePlayerName(),
                place = targetPlace.ToString(),
                playerX = 0f,
                memory = new MemorySaveState { worldId = "qv_" + Guid.NewGuid().ToString("N") }
            };
            PopulateCompletedOnboarding(next, true);
            next.journal.Add($"第 {targetDay} 天 · {GameClock.PeriodName(targetPeriod)}\n通过 QuickVerify 测试外挂直达日常循环。");
            StartCoroutine(ApplyFullStateRoutine(next, targetPlace, null,
                $"已直达 第 {targetDay} 天 · {GameClock.PeriodName(targetPeriod)}（全新日常时间线，8人已解锁相识）"));
        }

        IEnumerator AdvanceKeepingMemoriesRoutine(int targetDay, TimePeriod targetPeriod, PlaceId? destination)
        {
            busy = true;
            pulseBusy = false;
            var session = GameSession.Instance;
            try
            {
                GameUI.Instance?.CloseOverlayImmediately();
                session.FirstDay?.ResetForStateChange();
                session.Memory?.Conversations?.CancelAll("QuickVerify 快进时间");
                session.Dialogue?.Cancel();

                session.State.flags.RemoveAll(f => f != null && f.StartsWith("night_rest_pending_", StringComparison.Ordinal));
                session.State.day = targetDay;
                session.State.period = (int)targetPeriod;
                session.State.restActionDay = targetDay;
                session.State.restActions = targetPeriod == TimePeriod.Night ? 4 : (int)targetPeriod;
                if (session.State.firstDay != null) session.State.firstDay.phase = FirstDayPhase.Complete;

                session.Clock.Refresh();
                if (destination.HasValue && destination.Value != session.CurrentPlace)
                {
                    WorldDirector.Instance.Travel(destination.Value);
                    while (WorldDirector.Instance.IsTransitioning) yield return null;
                }
                else if (WorldDirector.Instance?.Stage != null)
                {
                    session.Memory?.Spawner?.Reload();
                    session.Memory?.Spawner?.PrepareStage(WorldDirector.Instance.Stage);
                }

                Time.timeScale = speedMultiplier;
                session.NotifyChanged();
                session.Save();
                string note = $"已快进至 第 {targetDay} 天 · {GameClock.PeriodName(targetPeriod)}（保留已有记忆与委托）";
                SetStatus(note);
                session.Story?.Notify(note);
            }
            finally { busy = false; }
        }

        public void JumpToFirstDayStage(FirstDayPhase stage)
        {
            if (busy) return;
            var session = GameSession.Instance;
            if (session == null || !session.IsReady) return;
            if (IsWaitingForCloudLogin()) { SetStatus("请先完成团队账号登录"); return; }

            var fd = FirstDayState.NewJourney();
            fd.introSeen = true;
            fd.arrivalFilmSeen = true;
            fd.invitationAccepted = true;
            fd.openingStarted = true;
            fd.stageVersion = 5;

            PlaceId place = PlaceId.Harbor;
            float x = -9f;
            TimePeriod period = TimePeriod.Afternoon;
            string label = stage.ToString();

            switch (stage)
            {
                case FirstDayPhase.Harbor:
                    fd.phase = FirstDayPhase.Harbor;
                    place = PlaceId.Harbor;
                    x = -9f;
                    period = TimePeriod.Afternoon;
                    label = "Day 1 · 码头初见 Z";
                    break;
                case FirstDayPhase.MeetIslanders:
                    fd.phase = FirstDayPhase.MeetIslanders;
                    fd.harborOpened = fd.harborReady = fd.announced = true;
                    fd.greeted = new List<string> { "z", "xiaoxiaoqing" }; // 2/3 greeted: talk to 1 more to trigger fireworks!
                    place = PlaceId.Square;
                    x = -1.5f;
                    period = TimePeriod.Afternoon;
                    label = "Day 1 · 市民广场破冰 (已认识 2/3，再聊 1 人即看烟花)";
                    break;
                case FirstDayPhase.WelcomeTask:
                    fd.phase = FirstDayPhase.WelcomeTask;
                    fd.harborOpened = fd.harborReady = fd.announced = true;
                    fd.greeted = FirstDayDirector.FirstDayCast.ToList();
                    place = PlaceId.Square;
                    x = 0f;
                    period = TimePeriod.Night;
                    label = "Day 1 · 烟花后广场迎新委托";
                    break;
                case FirstDayPhase.EveningReady:
                    fd.phase = FirstDayPhase.EveningReady;
                    fd.harborOpened = fd.harborReady = fd.announced = true;
                    fd.greeted = FirstDayDirector.FirstDayCast.ToList();
                    place = PlaceId.Square;
                    x = 0f;
                    period = TimePeriod.Night;
                    label = "Day 1 · 首夜直播就绪";
                    break;
                default:
                    JumpToDailyDay(2, TimePeriod.Morning, PlaceId.Street, true);
                    return;
            }

            fd.Sanitize();
            var next = new SaveData
            {
                started = true,
                day = 1,
                period = (int)period,
                restActionDay = 1,
                restActions = 0,
                playerName = ResolveActivePlayerName(),
                place = place.ToString(),
                playerX = x,
                firstDay = fd,
                memory = new MemorySaveState { worldId = "qv_d1_" + Guid.NewGuid().ToString("N") }
            };
            foreach (var metId in fd.greeted)
            {
                next.phone.metPeople.Add(new PhoneMetPerson
                {
                    actorId = metId,
                    day = 1,
                    period = (int)period,
                    place = place.ToString(),
                    source = "首日相识"
                });
            }
            StartCoroutine(ApplyFullStateRoutine(next, place, x, "已跳至 " + label));
        }

        public void CompleteBroadcastAndSleepToNextMorning()
        {
            if (busy) return;
            var session = GameSession.Instance;
            if (session == null || !session.IsReady || session.IsAtTitle)
            {
                JumpToDailyDay(2, TimePeriod.Morning, PlaceId.PlayerHome, true);
                return;
            }
            int nextDay = (session.FirstDay?.Active ?? false) ? 2 : session.State.day + 1;
            if (session.FirstDay?.Active ?? false)
            {
                JumpToDailyDay(2, TimePeriod.Morning, PlaceId.PlayerHome, true);
                return;
            }
            JumpToDailyDay(nextDay, TimePeriod.Morning, PlaceId.PlayerHome, false);
        }

        public void SkipActiveCutsceneOrSleep()
        {
            var session = GameSession.Instance;
            if (session == null || !session.IsReady) return;
            if (session.IsAtTitle)
            {
                JumpToDailyDay(2, TimePeriod.Morning, PlaceId.Street, true);
                return;
            }
            if (session.Clock.PendingNightRest)
            {
                session.State.place = nameof(PlaceId.PlayerHome);
                if (session.Clock.CompleteNightRest())
                {
                    session.FirstDay?.ResetForStateChange();
                    WorldDirector.Instance?.Travel(PlaceId.PlayerHome);
                    SetStatus($"已跳过睡眠过场，进入第 {session.State.day} 天上午");
                }
                return;
            }
            if (session.FirstDay != null && session.FirstDay.Active)
            {
                session.FirstDay.ResetForStateChange();
                Time.timeScale = speedMultiplier;
                GameUI.Instance?.SetTitleVisible(false);
                SetStatus("已中断当前首日过场/锁定，可自由操作或选择阶段跳转");
                return;
            }
            GameUI.Instance?.CloseOverlayImmediately();
            Time.timeScale = speedMultiplier;
            SetStatus("已恢复常规探索操控");
        }

        public void TeleportToScene(PlaceId destination, float? targetX = null)
        {
            if (busy) return;
            var session = GameSession.Instance;
            if (session == null || !session.IsReady) return;
            if (session.IsAtTitle)
            {
                JumpToDailyDay(2, TimePeriod.Morning, destination, true);
                return;
            }
            StartCoroutine(TeleportRoutine(destination, targetX, $"已瞬移至 {GameUI.PlaceName(destination)}"));
        }

        public void TeleportToNpc(string actorId)
        {
            if (busy || string.IsNullOrEmpty(actorId)) return;
            var session = GameSession.Instance;
            var def = SevenCharacterCatalog.Find(actorId);
            if (session == null || !session.IsReady || def == null) return;
            if (session.IsAtTitle)
            {
                StartCoroutine(BootThenTeleportNpcRoutine(actorId));
                return;
            }

            PlaceId targetPlace = session.Memory?.Spawner != null
                ? session.Memory.Spawner.ResolveScheduledPlace(actorId)
                : (def.SlotFor(session.Clock.Period)?.ResolvedPlace ?? def.Place);

            float targetX = def.SlotFor(session.Clock.Period)?.x ?? def.x;
            string cpText = session.State.memory?.checkpoint;
            if (!string.IsNullOrEmpty(cpText))
            {
                try
                {
                    var cp = JObject.Parse(cpText);
                    var ov = (cp["daily"]?["overrides"]?[actorId] ?? cp["world"]?["daily"]?["overrides"]?[actorId]) as JObject;
                    if (ov != null && (int?)ov["day"] == session.State.day && (int?)ov["period"] == session.State.period &&
                        Enum.TryParse((string)ov["place"], out PlaceId ovPlace))
                    {
                        targetPlace = ovPlace;
                        targetX = (float?)ov["x"] ?? targetX;
                    }
                }
                catch { }
            }

            StartCoroutine(TeleportNearActorRoutine(actorId, targetPlace, targetX));
        }

        IEnumerator BootThenTeleportNpcRoutine(string actorId)
        {
            JumpToDailyDay(2, TimePeriod.Morning, PlaceId.Street, true);
            while (busy) yield return null;
            yield return null;
            TeleportToNpc(actorId);
        }

        IEnumerator TeleportNearActorRoutine(string actorId, PlaceId targetPlace, float fallbackX)
        {
            yield return TeleportRoutine(targetPlace, fallbackX + 1.1f, null);
            var npc = GameSession.Instance?.Memory?.Spawner?.Find(actorId);
            var player = WorldDirector.Instance?.Player?.GetComponent<PlayerController>();
            var stage = WorldDirector.Instance?.Stage;
            if (npc != null && player != null && stage != null)
            {
                float limit = Mathf.Max(1f, stage.width / 2f - 1.5f);
                float side = npc.transform.position.x > 0 ? -1.1f : 1.1f;
                player.Teleport(new Vector2(Mathf.Clamp(npc.transform.position.x + side, -limit, limit), player.transform.position.y));
                WorldDirector.Instance.Follow?.Snap();
            }
            string msg = $"已瞬移到 {SevenCharacterCatalog.Name(actorId)} 身边（{GameUI.PlaceName(targetPlace)}）";
            SetStatus(msg);
            GameSession.Instance?.Story?.Notify(msg);
        }

        IEnumerator TeleportRoutine(PlaceId destination, float? targetX, string toast)
        {
            busy = true;
            var session = GameSession.Instance;
            var world = WorldDirector.Instance;
            try
            {
                GameUI.Instance?.CloseOverlayImmediately();
                session.Memory?.Conversations?.CancelAll("QuickVerify 瞬移");
                session.Dialogue?.Cancel();

                if (world.Stage == null || world.Stage.place != destination)
                {
                    // Bypass FirstDay Square greeting lock if developer explicitly teleports via QA plugin
                    bool wasMeetLock = session.FirstDay != null && session.FirstDay.Phase == FirstDayPhase.MeetIslanders && session.FirstDay.GreetedCount < 3;
                    if (wasMeetLock)
                    {
                        foreach (var id in FirstDayDirector.FirstDayCast.Take(3))
                            if (!session.State.firstDay.greeted.Contains(id)) session.State.firstDay.greeted.Add(id);
                    }
                    world.Travel(destination);
                    while (world.IsTransitioning) yield return null;
                }

                if (targetX.HasValue && world.Stage != null && world.Player != null)
                {
                    float limit = Mathf.Max(1f, world.Stage.width / 2f - 1.8f);
                    float clamped = Mathf.Clamp(targetX.Value, -limit, limit);
                    world.Player.GetComponent<PlayerController>()?.Teleport(new Vector2(clamped, .08f));
                    world.Follow?.Snap();
                    session.State.playerX = clamped;
                }

                Time.timeScale = speedMultiplier;
                session.Save();
                if (!string.IsNullOrEmpty(toast))
                {
                    SetStatus(toast);
                    session.Story?.Notify(toast);
                }
            }
            finally { busy = false; }
        }

        public void UnlockAllContacts()
        {
            var session = GameSession.Instance;
            if (session?.State == null || session.IsAtTitle) { SetStatus("请先进入游戏后再解锁联系人"); return; }
            if (session.State.phone == null) session.State.phone = new PhoneSaveState();
            int added = 0;
            foreach (string id in AllEightActors)
            {
                var actor = SevenCharacterCatalog.Find(id);
                if (actor == null) continue;
                if (!session.State.phone.metPeople.Any(p => p.actorId == id))
                {
                    session.State.phone.metPeople.Add(new PhoneMetPerson
                    {
                        actorId = id,
                        day = session.State.day,
                        period = session.State.period,
                        place = session.State.place,
                        source = "测试外挂解锁"
                    });
                    added++;
                }
            }
            session.NotifyChanged();
            session.Save();
            string msg = added > 0 ? $"已解锁新增 {added} 位岛民名片（共 8 人可手机私聊）" : "全部 8 位岛民名片均已处于解锁状态";
            SetStatus(msg);
            session.Story?.Notify(msg);
        }

        public void ForceDailyPulse()
        {
            if (IsPulseBusy)
            {
                const string waitMsg = "AI 日常脉冲正在生成中，请稍候…";
                SetStatus(waitMsg);
                GameSession.Instance?.Story?.Notify(waitMsg);
                return;
            }
            var session = GameSession.Instance ?? FindFirstObjectByType<GameSession>();
            var memory = session?.Memory;
            if (session == null || session.IsAtTitle || memory?.Client == null)
            {
                const string needGame = "请先进入小岛（或点击一键直达 Day 2）后再触发 AI 脉冲";
                SetStatus(needGame);
                session?.Story?.Notify(needGame);
                return;
            }
            if (session.State != null && session.State.day < 2 && (session.FirstDay?.Active ?? false))
            {
                const string needDay2 = "当前仍在首日引导阶段，请先直达 Day 2+ 再测试日常 AI 脉冲";
                SetStatus(needDay2);
                session.Story?.Notify(needDay2);
                return;
            }
            if (memory.PlayerChatOpen)
            {
                memory.Conversations?.CancelAll("QuickVerify 触发日常脉冲");
            }

            pulseBusy = true;
            pulseStartedAt = Time.unscaledTime;
            SetStatus("正在请求大模型生成岛民动态与主动来信（约 2～6 秒）…");
            session.Story?.Notify("正在生成岛民 AI 日常脉冲…");
            GetComponent<QuickVerifyOverlay>()?.RefreshDrawerButtons();

            var req = memory.Client.RequestBase();
            req.force = true;
            req.place = session.CurrentPlace.ToString();
            var met = memory.Daily != null ? memory.Daily.GatherMetActors() : AllEightActors;
            req.metActors = met != null && met.Length > 0 ? met : AllEightActors;

            memory.Client.PostDaily("/api/game/daily/pulse", req, reply =>
            {
                pulseBusy = false;
                memory.Daily?.SyncAfterExternalPulse();
                if (WorldDirector.Instance?.Stage != null && !WorldDirector.Instance.IsTransitioning && !memory.PlayerChatOpen)
                {
                    memory.Spawner?.Reload();
                    memory.Spawner?.PrepareStage(WorldDirector.Instance.Stage);
                }
                session.NotifyChanged();
                session.Save();

                string summary = FormatPulseSummary(reply?.pulseSummary);
                SetStatus(summary);
                session.Story?.Notify(summary);
                GetComponent<QuickVerifyOverlay>()?.RefreshDrawerButtons();
            }, err =>
            {
                pulseBusy = false;
                string failMsg = "脉冲失败：" + err;
                SetStatus(failMsg);
                session.Story?.Notify(failMsg);
                GetComponent<QuickVerifyOverlay>()?.RefreshDrawerButtons();
            }, 45, 15f);
        }

        static string FormatPulseSummary(JObject summary)
        {
            if (summary == null)
                return "AI 日常脉冲已完成 · 可按 Tab 查看手机来信或观察同屏岛民";
            var parts = new List<string>();
            if (summary["messagedActors"] is JArray msgArr && msgArr.Count > 0)
            {
                var names = msgArr.Select(x => SevenCharacterCatalog.Name((string)x["actorId"])).Distinct().ToArray();
                parts.Add("收到 " + string.Join("、", names) + " 的手机来信(按Tab查看)");
            }
            if (summary["approachActors"] is JArray appArr && appArr.Count > 0)
            {
                var names = appArr.Select(x => SevenCharacterCatalog.Name((string)x["actorId"])).Distinct().ToArray();
                parts.Add(string.Join("、", names) + " 主动上前搭话");
            }
            if (summary["movedActors"] is JArray movArr && movArr.Count > 0)
            {
                var moves = movArr.Select(x => SevenCharacterCatalog.Name((string)x["actorId"]) + "→" + ((string)x["placeName"] ?? (string)x["place"])).ToArray();
                parts.Add("临时动身：" + string.Join("，", moves));
            }
            if (parts.Count == 0)
            {
                var updated = (summary["updatedActors"] as JArray)?.Select(x => SevenCharacterCatalog.Name((string)x)).ToArray() ?? Array.Empty<string>();
                return updated.Length > 0
                    ? "AI 日常脉冲已完成（已评估 " + string.Join("、", updated) + "）"
                    : "AI 日常脉冲已完成 · 当前岛民维持既有作息";
            }
            return "AI 脉冲完成：" + string.Join(" · ", parts);
        }

        IEnumerator ApplyFullStateRoutine(SaveData nextState, PlaceId targetPlace, float? explicitX, string completionNote)
        {
            busy = true;
            pulseBusy = false;
            var session = GameSession.Instance;
            var world = WorldDirector.Instance;
            try
            {
                SetStatus("正在切换测试时间线…");
                bool wasAtTitle = session.IsAtTitle;

                var startPage = FindFirstObjectByType<StartPageView>();
                if (startPage != null) Destroy(startPage);

                GameUI.Instance?.CloseOverlayImmediately();
                session.FirstDay?.ResetForStateChange();
                session.Memory?.BeforeStateChange();
                session.Dialogue?.Cancel();

                if (wasAtTitle)
                {
                    yield return PackagedPlayConnection.Prepare();
                    if (PackagedPlayConnection.Error != null)
                    {
                        SetStatus("连接准备失败：" + PackagedPlayConnection.Error);
                        yield break;
                    }
                }

                nextState.Sanitize();
                if (nextState.memory == null) nextState.memory = new MemorySaveState();
                nextState.memory.Sanitize();

                session.State = nextState;
                session.IsAtTitle = false;
                session.SetOverlay(false);
                session.Story?.ResetTransientState();
                session.Clock?.Refresh();

                if (!Application.CanStreamedLevelBeLoaded(targetPlace.ToString()))
                    targetPlace = PlaceId.Street;

                world.Travel(targetPlace);
                while (world.IsTransitioning) yield return null;

                if (explicitX.HasValue && world.Stage != null && world.Player != null)
                {
                    float limit = Mathf.Max(1f, world.Stage.width / 2f - 1.8f);
                    float clamped = Mathf.Clamp(explicitX.Value, -limit, limit);
                    world.Player.GetComponent<PlayerController>()?.Teleport(new Vector2(clamped, .08f));
                    world.Follow?.Snap();
                    session.State.playerX = clamped;
                }

                if (MemoryRuntimeConfig.Enabled)
                {
                    if (session.Memory == null)
                    {
                        session.Memory = session.gameObject.AddComponent<MemoryGameController>();
                        session.Memory.Initialize(session, world);
                    }
                    else
                    {
                        session.Memory.AfterStateChange();
                    }
                    if (world.Stage != null) session.Memory.Spawner?.PrepareStage(world.Stage);
                }

                yield return null;
                Time.timeScale = speedMultiplier;
                GameUI.Instance?.SetTitleVisible(false);
                session.Story?.Evaluate();
                session.NotifyChanged();
                session.Save();
                session.FirstDay?.Resume();

                SetStatus(completionNote);
                session.Story?.Notify(completionNote);
            }
            finally
            {
                busy = false;
            }
        }

        void SetStatus(string text)
        {
            LastActionStatus = text ?? "";
            Debug.Log("[QuickVerify] " + LastActionStatus);
        }

        public void StageMeetingAndTeleportOutside(PlaceId roomPlace, PlaceId outsidePlace, string hostId, string visitorId, string reason)
        {
            if (busy) return;
            var session = GameSession.Instance ?? FindFirstObjectByType<GameSession>();
            if (session == null || !session.IsReady || session.IsAtTitle || session.Memory?.Client == null)
            {
                const string needGame = "请先点击「一键直达 Day 2」进入小岛后再安排室内密谈";
                SetStatus(needGame);
                session?.Story?.Notify(needGame);
                return;
            }
            if (session.State.day < 2 && (session.FirstDay?.Active ?? false))
            {
                const string needDay2 = "当前在首日引导，请先一键直达 Day 2+ 再体验贴墙偷听";
                SetStatus(needDay2);
                session.Story?.Notify(needDay2);
                return;
            }
            StartCoroutine(StageMeetingRoutine(roomPlace, outsidePlace, hostId, visitorId, reason));
        }

        IEnumerator StageMeetingRoutine(PlaceId roomPlace, PlaceId outsidePlace, string hostId, string visitorId, string reason)
        {
            busy = true;
            var session = GameSession.Instance;
            var world = WorldDirector.Instance;
            try
            {
                GameUI.Instance?.CloseOverlayImmediately();
                session.Memory?.Conversations?.CancelAll("QuickVerify 安排室内密谈");
                string roomName = GameUI.PlaceName(roomPlace);
                string hostName = SevenCharacterCatalog.Name(hostId);
                string visitorName = SevenCharacterCatalog.Name(visitorId);
                SetStatus($"正在向 MemoryLab 真实安排「{visitorName} + {hostName}」在{roomName}密谈…");

                bool done = false;
                string err = null;
                session.Memory.Client.PostStageMeeting(roomPlace, hostId, visitorId, reason,
                    _ => done = true,
                    e => { err = e; done = true; });
                while (!done) yield return null;
                if (err != null)
                {
                    SetStatus("安排室内密谈失败：" + err);
                    session.Story?.Notify("安排密谈失败：" + err);
                    yield break;
                }

                if (world != null)
                {
                    if (session.CurrentPlace != outsidePlace)
                    {
                        world.Travel(outsidePlace);
                        while (world.IsTransitioning) yield return null;
                    }
                    else if (world.Stage != null)
                    {
                        session.Memory?.Spawner?.Reload();
                        session.Memory?.Spawner?.PrepareStage(world.Stage);
                    }

                    // Position player right next to the target room's door so acoustic sonar triggers immediately
                    Interactable door = world.Interactables.FirstOrDefault(i => i != null && i.isDoor && i.destination == roomPlace);
                    if (door != null && world.Player != null && world.Stage != null)
                    {
                        float limit = Mathf.Max(1f, world.Stage.width / 2f - 1.6f);
                        float targetX = Mathf.Clamp(door.transform.position.x + 1.15f, -limit, limit);
                        world.Player.GetComponent<PlayerController>()?.Teleport(new Vector2(targetX, 0.08f));
                        world.Follow?.Snap();
                        session.State.playerX = targetX;
                    }
                }
                session.NotifyChanged();
                session.Save();
                string note = $"★ 已真实安排 {visitorName} 与 {hostName} 在{roomName}密谈！按 Q 贴墙偷听，或按 E 推门验证两人确实在里面";
                SetStatus(note);
                session.Story?.Notify(note);
            }
            finally
            {
                busy = false;
            }
        }
    }
}
#endif
