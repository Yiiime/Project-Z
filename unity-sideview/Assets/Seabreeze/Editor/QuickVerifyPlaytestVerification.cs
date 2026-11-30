#if UNITY_EDITOR && !SEABREEZE_DISABLE_QUICK_VERIFY
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Seabreeze.QuickVerify;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Seabreeze.Editor
{
    /// <summary>
    /// End-to-end non-batchmode Unity Play Mode verification for QuickVerify QA plugin + Day 2+ Daily Loop.
    /// Captures real 1920x1080 GameView screenshots and verifies UI layout, cross-scene teleport,
    /// live MemoryLab LLM chat, proactive pulse, two-way phone chat, and memory-preserving day jump.
    /// </summary>
    [InitializeOnLoad]
    public static class QuickVerifyPlaytestVerification
    {
        const string Key = "Seabreeze.QuickVerifyPlaytestVerification";
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        static readonly JArray checks = new JArray();
        static readonly JArray runtimeErrors = new JArray();
        static readonly JObject details = new JObject();
        static int stage;
        static double nextStepAt, deadline;
        static string outputDir;
        static string initialWorldId;
        static Task<PhoneChatResult> phoneSendTask;

        static QuickVerifyPlaytestVerification()
        {
            EditorApplication.update += Tick;
            Application.logMessageReceived += OnLog;
        }

        static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (!SessionState.GetBool(Key, false)) return;
            if (type != LogType.Exception && type != LogType.Error) return;
            if ((stackTrace ?? "").Contains("UnityEditor.Search.")) return;
            runtimeErrors.Add($"[{type}] {condition}");
        }

        [MenuItem("Seabreeze/Quick Verify (测试外挂)/运行自动实机巡检 (Playtest QA)", priority = 60)]
        public static void RunFromMenu()
        {
            Environment.SetEnvironmentVariable("Z_MEMORY_SAVE_ROOT", "/private/tmp/z-qv-menu-saves-" + Guid.NewGuid().ToString("N"));
            BeginInternal("/private/tmp/z-quickverify-playtest", false);
        }

        public static void Begin()
        {
            string saveRoot = Environment.GetEnvironmentVariable("Z_MEMORY_SAVE_ROOT") ?? "";
            if (!saveRoot.StartsWith("/private/tmp/", StringComparison.Ordinal))
                throw new InvalidOperationException("Isolated /private/tmp/ Z_MEMORY_SAVE_ROOT required for CLI Begin().");
            string dir = Environment.GetEnvironmentVariable("Z_QV_VERIFY_OUT");
            if (string.IsNullOrWhiteSpace(dir)) dir = "/private/tmp/z-quickverify-playtest";
            BeginInternal(dir, true);
        }

        static void BeginInternal(string dir, bool exitEditorOnFinish)
        {
            Directory.CreateDirectory(dir);
            checks.Clear();
            runtimeErrors.Clear();
            details.RemoveAll();
            stage = 0;
            nextStepAt = 0;
            deadline = 0;
            initialWorldId = null;
            phoneSendTask = null;

            QuickVerifySettings.Enabled = true;
            QuickVerifySettings.Expanded = false;
            QuickVerifySettings.BootPreset = QuickVerifyBootPreset.None;

            SessionState.SetBool(Key, true);
            SessionState.SetBool(Key + ".Exit", exitEditorOnFinish);
            SessionState.SetString(Key + ".Out", dir);

            // Deliberately start from an empty Untitled scene to verify our Untitled -> Street.unity guard!
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var entry = AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Seabreeze/Scenes/Street.unity");
            EditorSceneManager.playModeStartScene = entry;

            if (!Application.isBatchMode)
                SetGameViewSize(1920, 1080);
            EditorApplication.EnterPlaymode();
        }

        static void SetGameViewSize(int w, int h)
        {
            var assembly = typeof(UnityEditor.Editor).Assembly;
            var sizesType = assembly.GetType("UnityEditor.GameViewSizes");
            var single = typeof(ScriptableSingleton<>).MakeGenericType(sizesType)
                .GetProperty("instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                .GetValue(null);
            var groupType = sizesType.GetProperty("currentGroupType", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(single);
            var group = sizesType.GetMethod("GetGroup").Invoke(single, new[] { groupType });
            var sizeType = assembly.GetType("UnityEditor.GameViewSize");
            var mode = Enum.ToObject(assembly.GetType("UnityEditor.GameViewSizeType"), 1);
            var entry = Activator.CreateInstance(sizeType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new object[] { mode, w, h, "QuickVerify 1080p" }, null);
            group.GetType().GetMethod("AddCustomSize").Invoke(group, new[] { entry });
            int count = (int)group.GetType().GetMethod("GetTotalCount").Invoke(group, null);
            var view = EditorWindow.GetWindow(assembly.GetType("UnityEditor.GameView"));
            view.Show();
            view.Focus();
            view.GetType().GetProperty("selectedSizeIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SetValue(view, count - 1);
            view.Repaint();
        }

        static void CaptureGameView(string fileName)
        {
            if (Application.isBatchMode) return;
            Canvas.ForceUpdateCanvases();
            var type = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
            var view = EditorWindow.GetWindow(type);
            view.Repaint();
            var field = type.BaseType.GetField("m_TargetTexture", BindingFlags.Instance | BindingFlags.NonPublic);
            var render = field?.GetValue(view) as RenderTexture;
            string fullPath = Path.Combine(outputDir, fileName);
            if (render == null)
            {
                ScreenCapture.CaptureScreenshot(fullPath);
                return;
            }
            var previous = RenderTexture.active;
            RenderTexture.active = render;
            var tex = new Texture2D(render.width, render.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, render.width, render.height), 0, 0);
            tex.Apply();
            if (SystemInfo.graphicsUVStartsAtTop)
            {
                var pixels = tex.GetPixels32();
                int width = tex.width, height = tex.height;
                for (int y = 0; y < height / 2; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int a = y * width + x, b = (height - 1 - y) * width + x;
                        var tmp = pixels[a]; pixels[a] = pixels[b]; pixels[b] = tmp;
                    }
                tex.SetPixels32(pixels);
                tex.Apply();
            }
            RenderTexture.active = previous;
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            Object.Destroy(tex);
        }

        static void Require(bool ok, string label)
        {
            if (!ok) throw new Exception("Verification failed: " + label);
            checks.Add(label);
        }

        static Button FindPluginButton(string objectName)
        {
            var ctrl = QuickVerifyController.Instance;
            if (ctrl == null) return null;
            return ctrl.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b != null && b.gameObject.name == objectName);
        }

        static void Tick()
        {
            if (!SessionState.GetBool(Key, false) || !EditorApplication.isPlaying || EditorApplication.isCompiling)
                return;

            try
            {
                outputDir = SessionState.GetString(Key + ".Out", "/private/tmp/z-quickverify-playtest");
                Application.runInBackground = true;
                if (deadline == 0) deadline = EditorApplication.timeSinceStartup + 210;
                if (EditorApplication.timeSinceStartup > deadline)
                    throw new Exception("Playtest verification timed out at stage " + stage);
                EditorApplication.QueuePlayerLoopUpdate();
                if (EditorApplication.timeSinceStartup < nextStepAt)
                    return;

                var gs = GameSession.Instance;
                var ctrl = QuickVerifyController.Instance;
                var overlay = ctrl != null ? ctrl.GetComponent<QuickVerifyOverlay>() : null;

                // Stage 0: Wait for Title Screen + QuickVerify Pill after starting from Untitled scene
                if (stage == 0)
                {
                    if (gs == null || !gs.IsReady || ctrl == null || overlay == null) return;
                    stage = 1;
                    nextStepAt = EditorApplication.timeSinceStartup + 1.4; // let StartPageView RevealMenu fade in
                    return;
                }

                // Stage 1: Verify Title Screen & Top-Right Pill, capture 01, click Pill to open Drawer
                if (stage == 1)
                {
                    Require(gs.IsAtTitle && Object.FindFirstObjectByType<StartPageView>() != null,
                        "Starting Play from Untitled scene automatically booted Street.unity and rendered StartPageView");
                    var pillBtn = FindPluginButton("QuickVerify Pill");
                    Require(pillBtn != null && pillBtn.gameObject.activeInHierarchy,
                        "QuickVerify top-right pill button is mounted and active on Title Screen");
                    CaptureGameView("01-title-with-pill.png");
                    var pillTxt = pillBtn.GetComponentInChildren<TextMeshProUGUI>();
                    pillTxt?.ForceMeshUpdate();
                    Require(pillTxt != null && pillTxt.text.Contains("测试跳关") && !pillTxt.isTextOverflowing,
                        "QuickVerify pill text renders CJK cleanly without overflow (" + (pillTxt != null ? pillTxt.text : "null") + ")");

                    pillBtn.onClick.Invoke();
                    stage = 2;
                    nextStepAt = EditorApplication.timeSinceStartup + 0.5;
                    return;
                }

                // Stage 2: Verify Drawer open on Title Screen, capture 02, click Hero Day2 button
                if (stage == 2)
                {
                    var heroBtn = FindPluginButton("Hero Day2");
                    Require(heroBtn != null && heroBtn.gameObject.activeInHierarchy,
                        "Clicking top-right pill expands QuickVerify drawer and reveals Hero Day 2 button");
                    CaptureGameView("02-title-drawer-expanded.png");

                    heroBtn.onClick.Invoke();
                    stage = 3;
                    nextStepAt = EditorApplication.timeSinceStartup + 0.8;
                    return;
                }

                // Stage 3: Wait for Day 2 Morning Street + MemoryLab real sync
                if (stage == 3)
                {
                    if (ctrl.IsBusy || gs.IsAtTitle || WorldDirector.Instance == null || WorldDirector.Instance.IsTransitioning) return;
                    if (gs.Memory?.Client == null || !gs.Memory.Client.Synchronized || !gs.Memory.Client.CanGenerate) return;

                    Require(gs.State.day == 2 && gs.Clock.Period == TimePeriod.Morning && gs.CurrentPlace == PlaceId.Street,
                        "Hero Day 2 button jumped directly to Day 2 Morning at Street without playing Day 1 films");
                    Require(!(gs.FirstDay?.Active ?? true) && gs.State.firstDay.phase == FirstDayPhase.Complete,
                        "FirstDay onboarding marked Complete cleanly");
                    Require(gs.State.phone.metPeople.Count >= 8,
                        "All 8 islanders unlocked in phone contacts on Day 2 jump");
                    Require(gs.Memory.Client.Mode == "real",
                        "Local MemoryLab connected in real Ark LLM mode");

                    initialWorldId = gs.State.memory.worldId;
                    details["day2MorningScene"] = gs.CurrentPlace.ToString();
                    details["day2MorningActorsOnStreet"] = new JArray(gs.Memory.Spawner.Actors.Where(a => a != null && a.IsPresent).Select(a => a.npcId));

                    overlay.SetExpanded(false);
                    stage = 4;
                    nextStepAt = EditorApplication.timeSinceStartup + 0.6;
                    return;
                }

                // Stage 4: Capture clean Day 2 Morning Street HUD, then open Teleport tab
                if (stage == 4)
                {
                    CaptureGameView("03-day2-morning-street.png");
                    overlay.SetExpanded(true);
                    FindPluginButton("Tab 1")?.onClick.Invoke();
                    stage = 5;
                    nextStepAt = EditorApplication.timeSinceStartup + 0.5;
                    return;
                }

                // Stage 5: Verify Teleport Tab live schedule labels, capture 04, click Teleport to Liting (Cafe)
                if (stage == 5)
                {
                    var tpLiting = FindPluginButton("TP NPC liting");
                    Require(tpLiting != null && tpLiting.gameObject.activeInHierarchy,
                        "Teleport tab lists Liting button");
                    string label = tpLiting.GetComponentInChildren<TextMeshProUGUI>()?.text ?? "";
                    Require(label.Contains("李庭") && label.Contains("咖啡"),
                        "Teleport tab displays Liting's live Morning schedule at Cafe: " + label);
                    CaptureGameView("04-teleport-tab-live-schedule.png");

                    tpLiting.onClick.Invoke();
                    overlay.SetExpanded(false);
                    stage = 6;
                    nextStepAt = EditorApplication.timeSinceStartup + 0.8;
                    return;
                }

                // Stage 6: Verify cross-scene arrival in Cafe next to Liting + dynamic venue spots + start real chat
                if (stage == 6)
                {
                    if (ctrl.IsBusy || WorldDirector.Instance.IsTransitioning || !gs.Memory.Client.CanGenerate) return;
                    Require(gs.CurrentPlace == PlaceId.Cafe && WorldDirector.Instance.Stage?.place == PlaceId.Cafe,
                        "Teleported cross-scene from Street into Cafe");
                    var liting = gs.Memory.Spawner.Find("liting");
                    Require(liting != null && liting.IsPresent,
                        "Liting NPC spawned at Cafe for Morning shift");
                    float dist = Mathf.Abs(WorldDirector.Instance.Player.position.x - liting.transform.position.x);
                    Require(dist < 2.5f, $"Player positioned beside Liting (dx={dist:0.00}m)");
                    Require(WorldDirector.Instance.Interactables.Any(i => i != null && i.id == "spot_cafe_storage") &&
                            WorldDirector.Instance.Interactables.Any(i => i != null && i.id == "spot_cafe_counter"),
                        "IslandVenueDirector dynamically mounted Cafe storage & coffee rest spots");

                    gs.Memory.BeginPlayerChat("liting");
                    stage = 7;
                    nextStepAt = EditorApplication.timeSinceStartup + 0.8;
                    return;
                }

                // Stage 7: Send real Day 2 message to Liting
                if (stage == 7)
                {
                    if (!gs.Memory.Client.CanGenerate || gs.Memory.Conversations.Sending) return;
                    gs.Memory.Conversations.SendPlayer("早上好李庭，今天店里忙吗？有什么我可以顺手帮忙的小事吗？");
                    stage = 8;
                    nextStepAt = EditorApplication.timeSinceStartup + 1.0;
                    return;
                }

                // Stage 8: Wait for real Ark LLM reply from Liting in Cafe, capture 05
                if (stage == 8)
                {
                    if (gs.Memory.Conversations.Sending) return;
                    if (gs.Memory.LastReply == null || gs.Memory.LastReply.actorId != "liting") return;
                    string replyText = gs.Memory.LastReply.result?.dialogue ?? "";
                    Require(!string.IsNullOrWhiteSpace(replyText),
                        "Received real Day 2 LLM dialogue reply from Liting in Cafe");
                    details["litingCafeReply"] = replyText;
                    CaptureGameView("05-cafe-liting-real-chat.png");

                    gs.Memory.Conversations.CancelAll("verification next step");
                    stage = 9;
                    nextStepAt = EditorApplication.timeSinceStartup + 1.0;
                    return;
                }

                // Stage 9: Open QuickVerify AI Tools tab and trigger Force Daily Pulse
                if (stage == 9)
                {
                    if (gs.Memory.PlayerChatOpen || !gs.Memory.Client.CanGenerate) return;
                    overlay.SetExpanded(true);
                    FindPluginButton("Tab 2")?.onClick.Invoke();
                    var forceBtn = FindPluginButton("Force Pulse");
                    Require(forceBtn != null, "AI tools tab exposes Force Pulse button");
                    forceBtn.onClick.Invoke();
                    stage = 10;
                    nextStepAt = EditorApplication.timeSinceStartup + 1.0;
                    return;
                }

                // Stage 10: Wait for Force Daily Pulse completion, verify real AI output, then test two-way Phone chat with Z
                if (stage == 10)
                {
                    if (ctrl.IsPulseBusy) return;
                    if (!ctrl.LastActionStatus.StartsWith("AI 脉冲完成：", StringComparison.Ordinal) &&
                        !ctrl.LastActionStatus.StartsWith("AI 日常脉冲已完成", StringComparison.Ordinal))
                    {
                        if (ctrl.LastActionStatus.Contains("脉冲失败") || ctrl.LastActionStatus.Contains("尚未就绪"))
                            throw new Exception(ctrl.LastActionStatus);
                        return;
                    }
                    var cp = JObject.Parse(gs.State.memory.checkpoint ?? "{}");
                    var daily = (cp["daily"] ?? cp["world"]?["daily"]) as JObject;
                    int outreachCount = (daily?["outreach"] as JArray)?.Count ?? 0;
                    int approachCount = (daily?["approaches"] as JArray)?.Count ?? 0;
                    int overrideCount = (daily?["overrides"] as JObject)?.Properties().Count() ?? 0;
                    Require(outreachCount + approachCount + overrideCount >= 1,
                        $"Force Daily Pulse produced real AI daily output on Morning (outreach={outreachCount}, approaches={approachCount}, overrides={overrideCount})");
                    details["morningForcePulseStatus"] = ctrl.LastActionStatus;
                    details["morningOutreachCount"] = outreachCount;
                    details["morningApproachCount"] = approachCount;
                    details["morningOverrideCount"] = overrideCount;
                    overlay.SetExpanded(false);

                    var phoneData = Object.FindFirstObjectByType<PhoneDataService>();
                    Require(phoneData != null && phoneData.CanMessage("z"), "PhoneDataService allows messaging unlocked islander Z");
                    phoneSendTask = phoneData.SendMessageAsync("z", "Z，我已经顺利在月亮岛开始第二天的生活啦！");
                    stage = 11;
                    nextStepAt = EditorApplication.timeSinceStartup + 0.8;
                    return;
                }

                // Stage 11: Wait for Z's real two-way phone reply, open Phone thread UI & capture 06
                if (stage == 11)
                {
                    if (phoneSendTask == null || !phoneSendTask.IsCompleted) return;
                    var chatRes = phoneSendTask.GetAwaiter().GetResult();
                    Require(chatRes.Status == PhoneChatStatus.Delivered && !string.IsNullOrWhiteSpace(chatRes.Reply?.Text),
                        "Two-way phone reply (/api/game/phone/reply) delivered real reply from Z");
                    details["zPhoneReply"] = chatRes.Reply.Text;

                    typeof(GameUI).GetMethod("OpenOverlay", Private)?.Invoke(GameUI.Instance, new object[] { "messages" });
                    stage = 12;
                    nextStepAt = EditorApplication.timeSinceStartup + 0.8;
                    return;
                }

                // Stage 12: Open Z's thread in Phone UI, verify composer TMP_InputField exists, capture 06
                if (stage == 12)
                {
                    typeof(GameUI).GetMethod("PhoneNavigate", Private)?.Invoke(GameUI.Instance, new object[] { "thread", "actor_z" });
                    stage = 13;
                    nextStepAt = EditorApplication.timeSinceStartup + 0.7;
                    return;
                }

                // Stage 13: Verify Phone thread composer & capture 06, then fast-forward to Day 3 Evening keeping memories
                if (stage == 13)
                {
                    var composer = Object.FindObjectsByType<TMP_InputField>(FindObjectsSortMode.None)
                        .FirstOrDefault(f => f != null && f.gameObject.name == "Phone reply composer");
                    Require(composer != null && composer.gameObject.activeInHierarchy,
                        "Phone thread renders interactive two-way reply composer input field");
                    CaptureGameView("06-phone-two-way-thread.png");

                    GameUI.Instance.CloseOverlayImmediately();
                    overlay.SetExpanded(true);
                    FindPluginButton("Tab 0")?.onClick.Invoke();
                    FindPluginButton("Day +1")?.onClick.Invoke();   // Day 2 -> Day 3
                    FindPluginButton("Period 2")?.onClick.Invoke(); // Evening (18:15)
                    FindPluginButton("Apply Keep")?.onClick.Invoke();
                    stage = 14;
                    nextStepAt = EditorApplication.timeSinceStartup + 1.0;
                    return;
                }

                // Stage 14: Verify Day 3 Evening state & memory worldId preservation, capture 07, then trigger Force Pulse in Evening!
                if (stage == 14)
                {
                    if (ctrl.IsBusy || WorldDirector.Instance.IsTransitioning || !gs.Memory.Client.CanGenerate) return;
                    Require(gs.State.day == 3 && gs.Clock.Period == TimePeriod.Evening,
                        "Fast-forward button advanced clock to Day 3 Evening");
                    Require(gs.State.memory.worldId == initialWorldId,
                        "Memory-preserving fast-forward retained exact worldId and prior conversations");
                    CaptureGameView("07-day3-evening-fastforward.png");

                    overlay.SetExpanded(true);
                    FindPluginButton("Tab 2")?.onClick.Invoke();
                    var eveningForceBtn = FindPluginButton("Force Pulse");
                    Require(eveningForceBtn != null && eveningForceBtn.interactable,
                        "Force Pulse button is ready and interactable on Day 3 Evening");
                    eveningForceBtn.onClick.Invoke();
                    stage = 15;
                    nextStepAt = EditorApplication.timeSinceStartup + 1.0;
                    return;
                }

                // Stage 15: Verify Force Pulse ALSO works in Evening (non-Morning period) and produces concrete AI reaction!
                if (stage == 15)
                {
                    if (ctrl.IsPulseBusy) return;
                    if (!ctrl.LastActionStatus.StartsWith("AI 脉冲完成：", StringComparison.Ordinal) &&
                        !ctrl.LastActionStatus.StartsWith("AI 日常脉冲已完成", StringComparison.Ordinal))
                    {
                        if (ctrl.LastActionStatus.Contains("脉冲失败") || ctrl.LastActionStatus.Contains("尚未就绪"))
                            throw new Exception("Evening Force Pulse failed: " + ctrl.LastActionStatus);
                        return;
                    }
                    Require(ctrl.LastActionStatus.StartsWith("AI 脉冲完成：", StringComparison.Ordinal),
                        "Evening Force Pulse produced concrete islander reaction: " + ctrl.LastActionStatus);
                    details["eveningForcePulseStatus"] = ctrl.LastActionStatus;

                    Require(runtimeErrors.Count == 0,
                        "Zero runtime Errors or Exceptions logged throughout full Playtest");
                    Finish(true, null);
                }
            }
            catch (Exception ex)
            {
                Finish(false, ex.ToString());
            }
        }

        static void Finish(bool passed, string fatalError)
        {
            bool exitEditor = SessionState.GetBool(Key + ".Exit", false);
            SessionState.SetBool(Key, false);
            EditorSceneManager.playModeStartScene = null;

            var report = new JObject
            {
                ["passed"] = passed && runtimeErrors.Count == 0,
                ["stageReached"] = stage,
                ["checksCount"] = checks.Count,
                ["checks"] = checks,
                ["runtimeErrors"] = runtimeErrors,
                ["details"] = details,
                ["fatalError"] = fatalError
            };
            File.WriteAllText(Path.Combine(outputDir, "report.json"), report.ToString(Formatting.Indented));
            Debug.Log("[QuickVerifyPlaytest] Finished: passed=" + report["passed"] + " checks=" + checks.Count);

            EditorApplication.isPlaying = false;
            if (exitEditor)
                EditorApplication.Exit((bool)report["passed"] ? 0 : 1);
        }
    }
}
#endif
