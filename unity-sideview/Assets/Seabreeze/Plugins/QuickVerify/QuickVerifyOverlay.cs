#if (UNITY_EDITOR || DEVELOPMENT_BUILD || SEABREEZE_QUICK_VERIFY) && !SEABREEZE_DISABLE_QUICK_VERIFY
using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Seabreeze.QuickVerify
{
    [DefaultExecutionOrder(960)]
    public sealed class QuickVerifyOverlay : MonoBehaviour
    {
        static readonly Vector2 TL = new Vector2(0f, 1f);
        static readonly Vector2 TR = new Vector2(1f, 1f);
        static readonly Color GlassBg = new Color(0.055f, 0.095f, 0.165f, 0.95f);
        static readonly Color CardBg = new Color(0.11f, 0.17f, 0.27f, 0.88f);
        static readonly Color BtnBg = new Color(0.18f, 0.27f, 0.40f, 0.94f);
        static readonly Color AccentBg = new Color(0.36f, 0.31f, 0.56f, 0.96f);
        static readonly Color HighlightBg = new Color(0.18f, 0.47f, 0.43f, 0.98f);
        static readonly Color WarnBg = new Color(0.52f, 0.34f, 0.16f, 0.95f);
        static readonly Color TextMain = new Color(0.96f, 0.97f, 1f, 1f);
        static readonly Color TextDim = new Color(0.70f, 0.78f, 0.88f, 1f);

        Canvas rootCanvas;
        RectTransform canvasRect, pillRoot, panelRoot, bodyContent;
        TextMeshProUGUI pillLabel, headerStateText, footerStatusText;
        TMP_FontAsset chineseFont;

        [SerializeField] int activeTab;
        [SerializeField] int selectedDay = 2;
        [SerializeField] TimePeriod selectedPeriod = TimePeriod.Morning;
        float nextStatusRefresh;
        bool initialized;

        QuickVerifyController Controller => QuickVerifyController.Instance != null ? QuickVerifyController.Instance : GetComponent<QuickVerifyController>();
        static GameSession Session => GameSession.Instance != null ? GameSession.Instance : FindFirstObjectByType<GameSession>();

        static readonly (PlaceId place, string label)[] QuickScenes =
        {
            (PlaceId.Street, "公共街"),
            (PlaceId.Square, "市民广场"),
            (PlaceId.Cafe, "咖啡店"),
            (PlaceId.FlowerShop, "花店"),
            (PlaceId.PhotoStudio, "照相馆"),
            (PlaceId.Harbor, "码头"),
            (PlaceId.VisitorCenter, "游客中心"),
            (PlaceId.ResearchInterior, "研究所室内"),
            (PlaceId.CabinInterior, "森林木屋"),
            (PlaceId.BarInterior, "海风酒吧"),
            (PlaceId.Boardwalk, "海滨木栈道"),
            (PlaceId.GeneralStore, "海岛杂货铺"),
            (PlaceId.Beach, "东南沙滩"),
            (PlaceId.Summit, "山顶平台"),
            (PlaceId.PlayerHome, "玩家的家"),
            (PlaceId.ZHome, "Z 的家")
        };

        void Start()
        {
            EnsureBuilt();
        }

        void OnEnable()
        {
            if (Application.isPlaying) EnsureBuilt();
        }

        void EnsureBuilt()
        {
            if (initialized) return;
            var stale = transform.Find("QuickVerify Canvas");
            if (stale != null) DestroyImmediate(stale.gameObject);
            EnsureEventSystem();
            BuildCanvas();
            QuickVerifySettings.Changed -= SyncVisibility;
            QuickVerifySettings.Changed += SyncVisibility;
            SyncVisibility();
        }

        void OnDestroy()
        {
            QuickVerifySettings.Changed -= SyncVisibility;
        }

        void EnsureEventSystem()
        {
            if (EventSystem.current == null)
            {
                var es = new GameObject("QuickVerify EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                es.transform.SetParent(transform, false);
            }
        }

        void Update()
        {
            if (!initialized) return;
            bool enabled = QuickVerifySettings.Enabled;
            if (rootCanvas.enabled != enabled) rootCanvas.enabled = enabled;
            if (!enabled) return;

            var kb = Keyboard.current;
            if (kb != null)
            {
                // Ctrl+K works reliably on MacBooks even with Chinese IME active and without Fn key!
                bool ctrlOrCmd = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
                bool ctrlK = ctrlOrCmd && kb.kKey.wasPressedThisFrame;
                bool f9OrGrave = !IsTypingInInputField() && (kb.f9Key.wasPressedThisFrame || kb.backquoteKey.wasPressedThisFrame);
                if (ctrlK || f9OrGrave)
                    ToggleExpanded();
            }

            if (Time.unscaledTime >= nextStatusRefresh)
            {
                nextStatusRefresh = Time.unscaledTime + 0.35f;
                RefreshLiveTelemetry();
            }
        }

        static bool IsTypingInInputField()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected == null) return false;
            var tmp = selected.GetComponentInParent<TMP_InputField>();
            return tmp != null && tmp.isFocused;
        }

        public void ToggleExpanded()
        {
            SetExpanded(!QuickVerifySettings.Expanded);
        }

        public void SetExpanded(bool value)
        {
            QuickVerifySettings.Expanded = value;
            if (!initialized) return;
            panelRoot.gameObject.SetActive(value);
            if (value)
            {
                var s = Session?.State;
                if (s != null && s.day >= 2) selectedDay = s.day;
                RebuildTabContent();
                RefreshLiveTelemetry();
            }
        }

        public void RefreshDrawerButtons()
        {
            if (!initialized || panelRoot == null || !panelRoot.gameObject.activeSelf) return;
            RebuildTabContent();
            RefreshLiveTelemetry();
        }

        void SyncVisibility()
        {
            if (!initialized) return;
            rootCanvas.enabled = QuickVerifySettings.Enabled;
            panelRoot.gameObject.SetActive(QuickVerifySettings.Expanded);
            if (QuickVerifySettings.Expanded) RebuildTabContent();
        }

        void BuildCanvas()
        {
            chineseFont = Resources.Load<TMP_FontAsset>("Fonts/SeabreezeChinese") ?? TMP_Settings.defaultFontAsset;
            var go = new GameObject("QuickVerify Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            rootCanvas = go.GetComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            rootCanvas.sortingOrder = 2600; // Above StartPageView (320), FirstDayCinema (500-800), GameUI (100)
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasRect = (RectTransform)go.transform;

            // Top-right high-contrast clickable pill (uses only CJK + standard ASCII/symbols in SeabreezeChinese)
            pillRoot = MakeBox("QuickVerify Pill", canvasRect, TR, TR, new Vector2(-20f, -16f), new Vector2(340f, 44f), HighlightBg);
            var pillOutline = pillRoot.gameObject.AddComponent<Outline>();
            pillOutline.effectColor = new Color(0.85f, 0.96f, 0.94f, 0.55f);
            pillOutline.effectDistance = new Vector2(1.2f, -1.2f);
            var pillBtn = pillRoot.gameObject.AddComponent<Button>();
            pillBtn.targetGraphic = pillRoot.GetComponent<Image>();
            pillBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            pillBtn.onClick.AddListener(ToggleExpanded);
            pillLabel = MakeText("Pill text", pillRoot, TL, TL, Vector2.zero, new Vector2(340f, 44f), "★ 测试跳关 [Ctrl+K]", 15.5f, TextMain, TextAlignmentOptions.Center);
            pillLabel.textWrappingMode = TextWrappingModes.NoWrap;

            // Main expandable drawer
            panelRoot = MakeBox("QuickVerify Drawer", canvasRect, TR, TR, new Vector2(-20f, -68f), new Vector2(540f, 706f), GlassBg);
            var outline = panelRoot.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0.75f, 0.82f, 0.98f, 0.32f);
            outline.effectDistance = new Vector2(1.2f, -1.2f);

            // Header
            MakeText("Title", panelRoot, TL, TL, new Vector2(18f, -14f), new Vector2(390f, 28f), "★ QuickVerify 快速跳关测试外挂", 20f, TextMain);
            MakeBtn("Collapse", panelRoot, new Vector2(452f, -12f), new Vector2(72f, 30f), "收起 ×", () => SetExpanded(false), 14f, BtnBg);
            headerStateText = MakeText("Telemetry", panelRoot, TL, TL, new Vector2(18f, -46f), new Vector2(504f, 46f), "", 13.5f, TextDim);

            // Tabs
            string[] tabs = { "剧情 / 跳天", "找人 / 瞬移", "AI 校验 & 加速", "插拔设置" };
            float tabW = (504f - 18f) / tabs.Length;
            for (int i = 0; i < tabs.Length; i++)
            {
                int idx = i;
                MakeBtn("Tab " + i, panelRoot, new Vector2(18f + i * (tabW + 6f), -98f), new Vector2(tabW, 34f), tabs[i], () =>
                {
                    activeTab = idx;
                    RebuildTabContent();
                }, 15f, BtnBg);
            }

            // Scrollable body
            var scrollBox = MakeBox("Body viewport", panelRoot, TL, TL, new Vector2(18f, -142f), new Vector2(504f, 506f), new Color(1f, 1f, 1f, 0.02f));
            scrollBox.gameObject.AddComponent<RectMask2D>();
            var scroll = scrollBox.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 32f;
            scroll.viewport = scrollBox;
            bodyContent = MakeRect("Body content", scrollBox, TL, TL, Vector2.zero, new Vector2(504f, 506f));
            scroll.content = bodyContent;

            // Footer status bar
            footerStatusText = MakeText("Footer", panelRoot, TL, TL, new Vector2(18f, -656f), new Vector2(504f, 40f), "", 13f, new Color(0.95f, 0.87f, 0.65f));
            footerStatusText.overflowMode = TextOverflowModes.Ellipsis;

            initialized = true;
            panelRoot.gameObject.SetActive(QuickVerifySettings.Expanded);
            if (QuickVerifySettings.Expanded) RebuildTabContent();
            RefreshLiveTelemetry();
        }

        void RefreshLiveTelemetry()
        {
            var s = Session;
            var ctrl = Controller;
            if (s == null || !s.IsReady)
            {
                pillLabel.text = "★ 测试跳关 [Ctrl+K]";
                headerStateText.text = "等待游戏初始化…";
                return;
            }
            string where = s.IsAtTitle ? "标题页" : $"{GameUI.PlaceName(s.CurrentPlace)} ({s.CurrentPlace})";
            string dayInfo = s.IsAtTitle ? "标题页" : $"D{s.Clock.Day}·{GameClock.PeriodName(s.Clock.Period)}";
            string speedInfo = ctrl != null && ctrl.SpeedMultiplier > 1.01f ? $" {ctrl.SpeedMultiplier:0.#}x" : "";
            pillLabel.text = $"★ 测试跳关 · {dayInfo}{speedInfo} [Ctrl+K]";

            if (!panelRoot.gameObject.activeSelf) return;
            string phase = s.State?.firstDay != null ? s.State.firstDay.phase.ToString() : "Legacy";
            string connMode = CloudGameSession.Enabled ? "团队云端(线上)" : "本地服务(推荐)";
            string memStatus = s.Memory?.Client != null ? $"{s.Memory.Client.Status} (seq:{s.State?.memory?.acknowledgedSeq ?? 0})" : "未挂载";
            string actorsHere = s.Memory?.Spawner != null && s.Memory.Spawner.Actors.Count > 0
                ? string.Join("、", s.Memory.Spawner.Actors.Where(a => a != null && a.IsPresent).Select(a => SevenCharacterCatalog.Name(a.npcId)))
                : "无";
            var td = WorldTensionDirector.Instance;
            string tensionInfo = td != null
                ? $" | 张力:{Mathf.RoundToInt(td.EffectiveTension * 100f)}%({WorldTensionDirector.TierLabel(td.CurrentTier)}) Z疑:{Mathf.RoundToInt(td.ZSuspicion)} 警:{Mathf.RoundToInt(td.CompanyAlert)}"
                : "";
            headerStateText.text = $"状态：{dayInfo} | 场景：{where} | 阶段：{phase}{tensionInfo}\n连接：{connMode} · {memStatus} | 同屏：{actorsHere}";
            footerStatusText.text = ctrl != null ? ctrl.LastActionStatus : "";
        }

        void RebuildTabContent()
        {
            if (bodyContent == null) return;
            for (int i = bodyContent.childCount - 1; i >= 0; i--)
                Destroy(bodyContent.GetChild(i).gameObject);

            for (int i = 0; i < 4; i++)
            {
                var tabTr = panelRoot.Find("Tab " + i);
                if (tabTr != null) tabTr.GetComponent<Image>().color = i == activeTab ? AccentBg : BtnBg;
            }

            float y = 6f;

            if (activeTab == 0) y = BuildStoryAndDayTab(y);
            else if (activeTab == 1) y = BuildTeleportTab(y);
            else if (activeTab == 2) y = BuildAiToolsTab(y);
            else y = BuildSettingsTab(y);

            bodyContent.sizeDelta = new Vector2(504f, Mathf.Max(506f, y + 14f));
        }

        float BuildStoryAndDayTab(float y)
        {
            var ctrl = Controller;
            y = SectionHeader(y, "一键跳过首日 → 直入日常循环（标题页 / 视频过场中均可直接点）");
            MakeBtn("Hero Day2", bodyContent, new Vector2(8f, -y), new Vector2(488f, 46f),
                "★ 一键直达 Day 2 上午 · 公共街（完成首日相识 & 解锁全员手机）",
                () => ctrl?.JumpToDailyDay(2, TimePeriod.Morning, PlaceId.Street, true), 15.5f, HighlightBg);
            y += 54f;

            float w4 = (488f - 18f) / 4f;
            MakeBtn("Preset D2N", bodyContent, new Vector2(8f, -y), new Vector2(w4, 36f), "D2 夜晚(直播)",
                () => ctrl?.JumpToDailyDay(2, TimePeriod.Night, null, false), 14f, AccentBg);
            MakeBtn("Preset D3M", bodyContent, new Vector2(8f + (w4 + 6f), -y), new Vector2(w4, 36f), "D3 上午",
                () => ctrl?.JumpToDailyDay(3, TimePeriod.Morning, null, false), 14f, BtnBg);
            MakeBtn("Preset D5M", bodyContent, new Vector2(8f + 2 * (w4 + 6f), -y), new Vector2(w4, 36f), "D5 上午",
                () => ctrl?.JumpToDailyDay(5, TimePeriod.Morning, null, false), 14f, BtnBg);
            MakeBtn("Preset D8M", bodyContent, new Vector2(8f + 3 * (w4 + 6f), -y), new Vector2(w4, 36f), "D8 上午(破7天)",
                () => ctrl?.JumpToDailyDay(8, TimePeriod.Morning, null, false), 14f, BtnBg);
            y += 48f;

            y = SectionHeader(y, "自定义目标天数与时段（支持顺向保留记忆 / 全新重置）");
            var card = MakeBox("Custom Day Card", bodyContent, TL, TL, new Vector2(8f, -y), new Vector2(488f, 146f), CardBg);
            MakeBtn("Day -1", card, new Vector2(12f, -12f), new Vector2(68f, 34f), "-1 天", () => { selectedDay = Mathf.Max(2, selectedDay - 1); RebuildTabContent(); }, 14f, BtnBg);
            MakeText("Selected Day", card, TL, TL, new Vector2(88f, -12f), new Vector2(156f, 34f), $"目标：第 {selectedDay} 天", 17f, TextMain, TextAlignmentOptions.Center);
            MakeBtn("Day +1", card, new Vector2(252f, -12f), new Vector2(68f, 34f), "+1 天", () => { selectedDay++; RebuildTabContent(); }, 14f, BtnBg);
            MakeBtn("Day +3", card, new Vector2(328f, -12f), new Vector2(68f, 34f), "+3 天", () => { selectedDay += 3; RebuildTabContent(); }, 14f, BtnBg);
            MakeBtn("Day =10", card, new Vector2(404f, -12f), new Vector2(72f, 34f), "设 D10", () => { selectedDay = 10; RebuildTabContent(); }, 14f, BtnBg);

            TimePeriod[] periods = { TimePeriod.Morning, TimePeriod.Afternoon, TimePeriod.Evening, TimePeriod.Night };
            string[] pNames = { "上午 09:20", "午后 14:10", "傍晚 18:15", "夜晚(直播)" };
            float pw = (464f - 18f) / 4f;
            for (int i = 0; i < 4; i++)
            {
                var p = periods[i];
                MakeBtn("Period " + i, card, new Vector2(12f + i * (pw + 6f), -54f), new Vector2(pw, 34f), pNames[i],
                    () => { selectedPeriod = p; RebuildTabContent(); }, 14f, selectedPeriod == p ? AccentBg : BtnBg);
            }

            MakeBtn("Apply Keep", card, new Vector2(12f, -98f), new Vector2(236f, 36f), "→ 快进至此（顺向保留记忆）",
                () => ctrl?.JumpToDailyDay(selectedDay, selectedPeriod, null, false), 14f, HighlightBg);
            MakeBtn("Apply Fresh", card, new Vector2(256f, -98f), new Vector2(220f, 36f), "新建时间线跳至此日",
                () => ctrl?.JumpToDailyDay(selectedDay, selectedPeriod, PlaceId.Street, true), 14f, BtnBg);
            y += 158f;

            y = SectionHeader(y, "当前单步推进 & 过场跳过");
            float w2 = (488f - 8f) / 2f;
            MakeBtn("Step Period", bodyContent, new Vector2(8f, -y), new Vector2(w2, 36f), "推进 +1 个时段",
                () =>
                {
                    var gs = GameSession.Instance;
                    if (gs == null || gs.IsAtTitle) { ctrl?.JumpToDailyDay(2, TimePeriod.Afternoon, PlaceId.Street, true); return; }
                    if (gs.Clock.Period < TimePeriod.Night) ctrl?.JumpToDailyDay(gs.State.day, gs.Clock.Period + 1, null, false);
                    else ctrl?.CompleteBroadcastAndSleepToNextMorning();
                }, 14f, BtnBg);
            MakeBtn("Step Next Morning", bodyContent, new Vector2(8f + w2 + 8f, -y), new Vector2(w2, 36f), "结算跨夜 → 次日早晨(保记忆)",
                () => ctrl?.CompleteBroadcastAndSleepToNextMorning(), 14f, BtnBg);
            y += 44f;

            MakeBtn("Step Night", bodyContent, new Vector2(8f, -y), new Vector2(w2, 36f), "直达今晚夜晚（开放直播）",
                () =>
                {
                    int d = GameSession.Instance?.State != null ? Mathf.Max(2, GameSession.Instance.State.day) : 2;
                    ctrl?.JumpToDailyDay(d, TimePeriod.Night, null, false);
                }, 14f, BtnBg);
            MakeBtn("Skip Cutscene", bodyContent, new Vector2(8f + w2 + 8f, -y), new Vector2(w2, 36f), "跳过当前过场 / 睡眠锁定",
                () => ctrl?.SkipActiveCutsceneOrSleep(), 14f, BtnBg);
            y += 50f;

            y = SectionHeader(y, "首日（Day 1）分段跳关校验");
            MakeBtn("D1 Harbor", bodyContent, new Vector2(8f, -y), new Vector2(w4, 34f), "码头见 Z",
                () => ctrl?.JumpToFirstDayStage(FirstDayPhase.Harbor), 13f, BtnBg);
            MakeBtn("D1 Square", bodyContent, new Vector2(8f + (w4 + 6f), -y), new Vector2(w4, 34f), "广场破冰(2/3)",
                () => ctrl?.JumpToFirstDayStage(FirstDayPhase.MeetIslanders), 13f, BtnBg);
            MakeBtn("D1 Task", bodyContent, new Vector2(8f + 2 * (w4 + 6f), -y), new Vector2(w4, 34f), "迎新委托",
                () => ctrl?.JumpToFirstDayStage(FirstDayPhase.WelcomeTask), 13f, BtnBg);
            MakeBtn("D1 Live", bodyContent, new Vector2(8f + 3 * (w4 + 6f), -y), new Vector2(w4, 34f), "首夜直播前",
                () => ctrl?.JumpToFirstDayStage(FirstDayPhase.EveningReady), 13f, BtnBg);
            return y + 42f;
        }

        float BuildTeleportTab(float y)
        {
            var ctrl = Controller;
            var gs = Session;
            y = SectionHeader(y, "一键追人：瞬移到岛民当前所在场景与身旁（实时显示当期去向）");
            float w2 = (488f - 8f) / 2f;
            var actors = SevenCharacterCatalog.Actors;
            for (int i = 0; i < actors.Length; i++)
            {
                var actor = actors[i];
                PlaceId where = gs != null && !gs.IsAtTitle && gs.Memory?.Spawner != null
                    ? gs.Memory.Spawner.ResolveScheduledPlace(actor.id)
                    : (actor.SlotFor(gs != null ? gs.Clock.Period : TimePeriod.Morning)?.ResolvedPlace ?? actor.Place);
                string caption = $"› {actor.displayName}  ·  {GameUI.PlaceName(where)}";
                string id = actor.id;
                float x = 8f + (i % 2) * (w2 + 8f);
                float rowY = y + (i / 2) * 42f;
                MakeBtn("TP NPC " + id, bodyContent, new Vector2(x, -rowY), new Vector2(w2, 36f), caption,
                    () => ctrl?.TeleportToNpc(id), 14f, AccentBg);
            }
            y += ((actors.Length + 1) / 2) * 42f + 10f;

            y = SectionHeader(y, "月亮岛主要场所瞬移（自动解除广场迎新围栏）");
            float w3 = (488f - 12f) / 3f;
            for (int i = 0; i < QuickScenes.Length; i++)
            {
                var entry = QuickScenes[i];
                float x = 8f + (i % 3) * (w3 + 6f);
                float rowY = y + (i / 3) * 40f;
                MakeBtn("TP Scene " + entry.place, bodyContent, new Vector2(x, -rowY), new Vector2(w3, 34f), entry.label,
                    () => ctrl?.TeleportToScene(entry.place), 14f, BtnBg);
            }
            return y + ((QuickScenes.Length + 2) / 3) * 40f + 8f;
        }

        float BuildAiToolsTab(float y)
        {
            var ctrl = Controller;
            bool pulsing = ctrl != null && ctrl.IsPulseBusy;
            y = SectionHeader(y, "Day 2+ AI 议程、主动来信与手机调试");
            var pulseBtn = MakeBtn("Force Pulse", bodyContent, new Vector2(8f, -y), new Vector2(488f, 44f),
                pulsing ? "… 正在请求大模型生成 AI 脉冲（约 2～6 秒）…" : "★ 立即强制触发 AI 日常脉冲 (/api/game/daily/pulse · force)",
                () => Controller?.ForceDailyPulse(), 15f, pulsing ? WarnBg : HighlightBg);
            pulseBtn.interactable = !pulsing;
            y += 52f;

            MakeBtn("Unlock Contacts", bodyContent, new Vector2(8f, -y), new Vector2(488f, 40f),
                "✓ 一键解锁全部 8 位岛民相识名片（含梨园，立即可测手机私聊）",
                () => Controller?.UnlockAllContacts(), 15f, AccentBg);
            y += 50f;

            float w2 = (488f - 8f) / 2f;
            MakeBtn("Open Phone", bodyContent, new Vector2(8f, -y), new Vector2(w2, 38f), "打开手机面板 (Tab)",
                () =>
                {
                    if (GameUI.Instance != null && GameSession.Instance != null && !GameSession.Instance.IsAtTitle)
                    {
                        SetExpanded(false);
                        GameSession.Instance.Clock.Refresh();
                        typeof(GameUI).GetMethod("OpenOverlay", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                            ?.Invoke(GameUI.Instance, new object[] { "phone" });
                    }
                }, 14f, BtnBg);
            MakeBtn("Open Live", bodyContent, new Vector2(8f + w2 + 8f, -y), new Vector2(w2, 38f), "直接进入晚间直播间",
                () =>
                {
                    var gs = GameSession.Instance;
                    if (gs == null || gs.IsAtTitle) return;
                    if (!gs.Clock.LiveReady) ctrl?.JumpToDailyDay(Mathf.Max(2, gs.State.day), TimePeriod.Night, null, false);
                    SetExpanded(false);
                    typeof(GameUI).GetMethod("OpenOverlay", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        ?.Invoke(GameUI.Instance, new object[] { "live" });
                }, 14f, BtnBg);
            y += 50f;

            y = SectionHeader(y, "测试跑图 / 同行 / 等待加速（打开菜单自动暂停不受影响）");
            float w3 = (488f - 12f) / 3f;
            float cur = ctrl != null ? ctrl.SpeedMultiplier : 1f;
            MakeBtn("Speed 1x", bodyContent, new Vector2(8f, -y), new Vector2(w3, 38f), "1x 正常速度",
                () => { ctrl?.SetSpeed(1f); RebuildTabContent(); }, 14f, Mathf.Approximately(cur, 1f) ? AccentBg : BtnBg);
            MakeBtn("Speed 2x", bodyContent, new Vector2(8f + w3 + 6f, -y), new Vector2(w3, 38f), "2x 双倍快走",
                () => { ctrl?.SetSpeed(2f); RebuildTabContent(); }, 14f, Mathf.Approximately(cur, 2f) ? AccentBg : BtnBg);
            MakeBtn("Speed 4x", bodyContent, new Vector2(8f + 2 * (w3 + 6f), -y), new Vector2(w3, 38f), "4x 极速跑图",
                () => { ctrl?.SetSpeed(4f); RebuildTabContent(); }, 14f, Mathf.Approximately(cur, 4f) ? AccentBg : BtnBg);
            y += 50f;

            var td = WorldTensionDirector.Instance;
            y = SectionHeader(y, "★ 支柱 7 · 世界故障感官 & 对话微反应调试（零延迟沉浸演出）");
            float curOvr = td != null ? td.DebugOverride : -1f;
            float w5 = (488f - 24f) / 5f;
            MakeBtn("Tension Auto", bodyContent, new Vector2(8f, -y), new Vector2(w5, 36f), "实时自动",
                () => { td?.SetDebugOverride(-1f); RebuildTabContent(); }, 13.5f, curOvr < 0f ? HighlightBg : BtnBg);
            MakeBtn("Tension 0", bodyContent, new Vector2(8f + (w5 + 6f), -y), new Vector2(w5, 36f), "平静 0%",
                () => { td?.SetDebugOverride(0f); RebuildTabContent(); }, 13.5f, Mathf.Approximately(curOvr, 0f) ? AccentBg : BtnBg);
            MakeBtn("Tension 35", bodyContent, new Vector2(8f + 2 * (w5 + 6f), -y), new Vector2(w5, 36f), "异样 35%",
                () => { td?.SetDebugOverride(0.35f); RebuildTabContent(); }, 13.5f, Mathf.Approximately(curOvr, 0.35f) ? AccentBg : BtnBg);
            MakeBtn("Tension 68", bodyContent, new Vector2(8f + 3 * (w5 + 6f), -y), new Vector2(w5, 36f), "裂痕 68%",
                () => { td?.SetDebugOverride(0.68f); RebuildTabContent(); }, 13.5f, Mathf.Approximately(curOvr, 0.68f) ? WarnBg : BtnBg);
            MakeBtn("Tension 95", bodyContent, new Vector2(8f + 4 * (w5 + 6f), -y), new Vector2(w5, 36f), "失控 95%",
                () => { td?.SetDebugOverride(0.95f); RebuildTabContent(); }, 13.5f, Mathf.Approximately(curOvr, 0.95f) ? new Color(0.58f, 0.18f, 0.24f, 0.96f) : BtnBg);
            y += 44f;

            MakeBtn("Pulse Glitch", bodyContent, new Vector2(8f, -y), new Vector2(w3, 36f), "* 扫描线故障",
                () => td?.TriggerAnomalyPulse(0.85f, AnomalyPulseKind.ScanlineTear, "CH-07  //  SIGNAL TEAR"), 13.5f, AccentBg);
            MakeBtn("Pulse Flicker", bodyContent, new Vector2(8f + w3 + 6f, -y), new Vector2(w3, 36f), "* 摄影棚灯闪",
                () => td?.TriggerAnomalyPulse(0.90f, AnomalyPulseKind.StudioFlicker, "STAGE-DOME  //  LAMP DIP"), 13.5f, AccentBg);
            MakeBtn("Alert +25", bodyContent, new Vector2(8f + 2 * (w3 + 6f), -y), new Vector2(w3, 36f), "! 警戒 +25",
                () => { td?.AddCompanyAlert(25f, "X-CORP  //  ALERT +25"); RebuildTabContent(); }, 13.5f, WarnBg);
            y += 48f;

            y = SectionHeader(y, "★ 支柱 2 · 拍照取证 & 贴墙声波偷听调试（验证真实同室 NPC）");
            MakeBtn("Open Viewfinder", bodyContent, new Vector2(8f, -y), new Vector2(488f, 38f),
                "[C] 打开侦探取景器（实景扫描线索框 → Space/P 咔嚓 → 对话左下角出示照片）",
                () =>
                {
                    SetExpanded(false);
                    PhotoCaptureService.Instance?.SetViewfinderOpen(true);
                }, 14f, HighlightBg);
            y += 44f;

            MakeBtn("Stage Flower Meeting", bodyContent, new Vector2(8f, -y), new Vector2(w2, 40f),
                "花店密谈(周伯伯+晴野) → 传至门外",
                () =>
                {
                    SetExpanded(false);
                    ctrl?.StageMeetingAndTeleportOutside(PlaceId.FlowerShop, PlaceId.Street, "xiaoxiaoqing", "zhou_bobo",
                        "上午顺路来花店和晴野低声核对岛上照片与来客近况");
                }, 13.5f, AccentBg);
            MakeBtn("Stage Lab Meeting", bodyContent, new Vector2(8f + w2 + 8f, -y), new Vector2(w2, 40f),
                "研究所密谈(周伯伯+阿星) → 传至门外",
                () =>
                {
                    SetExpanded(false);
                    ctrl?.StageMeetingAndTeleportOutside(PlaceId.ResearchInterior, PlaceId.Research, "axing", "zhou_bobo",
                        "上山来研究所和阿星核对昨晚信号与设备异常记录");
                }, 13.5f, AccentBg);
            return y + 50f;
        }

        float BuildSettingsTab(float y)
        {
            y = SectionHeader(y, "启动自动直达预设（保存后下次点 Play 免点标题页直接进！）");
            var preset = QuickVerifySettings.BootPreset;
            MakeBtn("Boot None", bodyContent, new Vector2(8f, -y), new Vector2(488f, 38f),
                (preset == QuickVerifyBootPreset.None ? "✓ " : "") + "正常启动：停留在标题页（可随时点右上角或 Ctrl+K 跳关）",
                () => { QuickVerifySettings.BootPreset = QuickVerifyBootPreset.None; RebuildTabContent(); }, 14f,
                preset == QuickVerifyBootPreset.None ? AccentBg : BtnBg);
            y += 44f;

            MakeBtn("Boot D2M", bodyContent, new Vector2(8f, -y), new Vector2(488f, 38f),
                (preset == QuickVerifyBootPreset.Day2Morning ? "✓ " : "") + "极速测试：点击 Play 后自动跳过片头，直达 Day 2 上午",
                () => { QuickVerifySettings.BootPreset = QuickVerifyBootPreset.Day2Morning; RebuildTabContent(); }, 14f,
                preset == QuickVerifyBootPreset.Day2Morning ? HighlightBg : BtnBg);
            y += 44f;

            MakeBtn("Boot D2N", bodyContent, new Vector2(8f, -y), new Vector2(488f, 38f),
                (preset == QuickVerifyBootPreset.Day2NightLive ? "✓ " : "") + "直播测试：点击 Play 后自动直达 Day 2 夜晚（直播就绪）",
                () => { QuickVerifySettings.BootPreset = QuickVerifyBootPreset.Day2NightLive; RebuildTabContent(); }, 14f,
                preset == QuickVerifyBootPreset.Day2NightLive ? HighlightBg : BtnBg);
            y += 54f;

            y = SectionHeader(y, "可插拔与彻底卸载说明");
            MakeText("Pluggable Note", bodyContent, TL, TL, new Vector2(10f, -y), new Vector2(484f, 118f),
                "1. 快捷键：Ctrl+K（Mac 免 Fn 且兼容中文输入法）、F9 或点击右上角胶囊均可开关。\n" +
                "2. 正式发布自动剥离：仅在 UNITY_EDITOR / DEVELOPMENT_BUILD 编译生效，正式打包零残留。\n" +
                "3. 物理可插拔：核心工程零引用本目录，直接移走 Assets/Seabreeze/Plugins/QuickVerify 即可物理卸载。",
                13.5f, TextDim);
            y += 126f;

            MakeBtn("Disable Overlay", bodyContent, new Vector2(8f, -y), new Vector2(488f, 38f),
                "× 隐藏并停用测试外挂（可在 Seabreeze 顶部菜单重新启用）",
                () => QuickVerifySettings.Enabled = false, 14f, new Color(0.45f, 0.22f, 0.25f, 0.94f));
            return y + 48f;
        }

        float SectionHeader(float y, string title)
        {
            MakeText("Section", bodyContent, TL, TL, new Vector2(8f, -y), new Vector2(488f, 24f), title, 14f, TextDim);
            return y + 26f;
        }

        static RectTransform MakeRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = anchorMax;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            return rt;
        }

        static RectTransform MakeBox(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 size, Color color)
        {
            var rt = MakeRect(name, parent, anchorMin, anchorMax, anchoredPos, size);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            return rt;
        }

        TextMeshProUGUI MakeText(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 size, string value, float fontSize, Color color, TextAlignmentOptions align = TextAlignmentOptions.TopLeft)
        {
            var rt = MakeRect(name, parent, anchorMin, anchorMax, anchoredPos, size);
            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (chineseFont != null) tmp.font = chineseFont;
            tmp.text = value ?? "";
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = align;
            tmp.richText = false;
            tmp.raycastTarget = false;
            tmp.lineSpacing = 3f;
            return tmp;
        }

        Button MakeBtn(string name, Transform parent, Vector2 anchoredPos, Vector2 size, string label, Action onClick, float fontSize, Color fill)
        {
            var rt = MakeBox(name, parent, TL, TL, anchoredPos, size, fill);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = rt.GetComponent<Image>();
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = btn.colors;
            colors.highlightedColor = new Color(Mathf.Min(1f, fill.r + 0.12f), Mathf.Min(1f, fill.g + 0.12f), Mathf.Min(1f, fill.b + 0.12f), 1f);
            colors.pressedColor = new Color(fill.r * 0.8f, fill.g * 0.8f, fill.b * 0.8f, 1f);
            btn.colors = colors;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = MakeText("Label", rt, TL, TL, new Vector2(6f, 0f), new Vector2(size.x - 12f, size.y), label, fontSize, TextMain, TextAlignmentOptions.Center);
            txt.overflowMode = TextOverflowModes.Ellipsis;
            txt.textWrappingMode = TextWrappingModes.NoWrap;
            return btn;
        }
    }
}
#endif
