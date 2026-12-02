using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static Seabreeze.UIPrimitives;

namespace Seabreeze
{
    /// <summary>
    /// Pillar 2 wall-proximity acoustic sonar & real adjacent-room A2A eavesdropping controller.
    /// Strictly verifies >=2 real NPCs are genuinely co-located inside an adjacent indoor room
    /// (via SevenNpcSpawner.GetActorsActuallyInPlace & MemoryLab /api/game/eavesdrop) before showing
    /// the concentric sonar ring, through-wall murmur audio, and [Q] eavesdrop interaction.
    /// </summary>
    public sealed class WallEavesdropController : MonoBehaviour
    {
        public static WallEavesdropController Instance { get; private set; }
        public static bool IsAnyListening => Instance != null && Instance.listening;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Instance = null; }

        static readonly HashSet<PlaceId> IndoorPlaces = new HashSet<PlaceId>
        {
            PlaceId.FlowerShop,
            PlaceId.Cafe,
            PlaceId.PhotoStudio,
            PlaceId.ResearchInterior,
            PlaceId.CabinInterior,
            PlaceId.VisitorCenter,
            PlaceId.GeneralStore,
            PlaceId.BarInterior,
            PlaceId.ZHome,
            PlaceId.ZBedroom,
            PlaceId.CaptainHome,
            PlaceId.LiTingHome,
            PlaceId.ZiqingHome,
            PlaceId.ZhouHome,
            PlaceId.RestaurantInterior
        };

        const float DetectRadius = 4.9f;
        const float PromptRadius = 2.75f;

        static readonly Color SonarCyan = new Color(0.42f, 0.92f, 0.98f, 1f);
        static readonly Color SonarGold = new Color(0.98f, 0.80f, 0.36f, 1f);
        static readonly Color DarkGlass = new Color(0.04f, 0.08f, 0.14f, 0.92f);

        static readonly int ColorProp = Shader.PropertyToID("_Color");
        static readonly int ListenColorProp = Shader.PropertyToID("_ListenColor");
        static readonly int SpeakerTintProp = Shader.PropertyToID("_SpeakerTint");
        static readonly int IntensityProp = Shader.PropertyToID("_Intensity");
        static readonly int ListeningProp = Shader.PropertyToID("_Listening");
        static readonly int VoiceEnergyProp = Shader.PropertyToID("_VoiceEnergy");
        static readonly int UnscaledTimeProp = Shader.PropertyToID("_UnscaledTime");

        GameSession session;
        Canvas canvas;
        RectTransform root;
        RectTransform sonarRect;
        RawImage sonarImage;
        Material sonarMaterial;

        RectTransform promptRect;
        CanvasGroup promptGroup;
        TextMeshProUGUI promptLabel;

        RectTransform panelRect;
        CanvasGroup panelGroup;
        TextMeshProUGUI panelHeader, panelSpeaker, panelBody, panelFooter;
        readonly List<Image> eqBars = new List<Image>();

        Interactable activeDoor;
        readonly List<string> activeActors = new List<string>();
        readonly HashSet<string> recordedSlots = new HashSet<string>(StringComparer.Ordinal);

        float nextScanAt;
        float sonarIntensity;
        float listenBlend;
        float voiceEnergy = 0.25f;
        Color speakerTint = SonarGold;
        bool listening;
        bool cancelRequested;
        bool advanceRequested;
        Coroutine listenRoutine;

        public Interactable ActiveDoor => activeDoor;
        public bool IsListening => listening;

        public static bool IsIndoorRoom(PlaceId place) => IndoorPlaces.Contains(place);

        public void Initialize(GameSession owner)
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            session = owner;
            BuildUI();
            if (session != null) session.TravelRequested += OnTravelRequested;
        }

        void OnDestroy()
        {
            if (session != null) session.TravelRequested -= OnTravelRequested;
            if (sonarMaterial != null) Destroy(sonarMaterial);
            if (AmbientAudio.Instance != null) AmbientAudio.Instance.SetWallMurmur(0f);
            if (Instance == this) Instance = null;
        }

        void OnTravelRequested(PlaceId _)
        {
            StopListeningImmediate();
            activeDoor = null;
            activeActors.Clear();
            nextScanAt = 0f;
        }

        void BuildUI()
        {
            var go = new GameObject("Wall Eavesdrop Overlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 132; // Above world sprites, below Glitch (140), Viewfinder (145) & Dialogue (150)
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = Style.ReferenceResolution;
            scaler.matchWidthOrHeight = 0.5f;
            root = (RectTransform)go.transform;

            // 1. World-tracked acoustic sonar ring
            var sonarGo = new GameObject("Acoustic Sonar Ring", typeof(RectTransform), typeof(RawImage));
            sonarGo.transform.SetParent(root, false);
            sonarRect = sonarGo.GetComponent<RectTransform>();
            sonarRect.anchorMin = sonarRect.anchorMax = new Vector2(0.5f, 0.5f);
            sonarRect.sizeDelta = new Vector2(220f, 220f);
            sonarImage = sonarGo.GetComponent<RawImage>();
            sonarImage.raycastTarget = false;
            var shader = Shader.Find("Hidden/Seabreeze/AcousticSonarRing") ?? Resources.Load<Shader>("Atmosphere/AcousticSonarRing");
            if (shader != null)
            {
                sonarMaterial = new Material(shader) { hideFlags = HideFlags.DontSave };
                sonarMaterial.SetColor(ColorProp, SonarCyan);
                sonarMaterial.SetColor(ListenColorProp, SonarGold);
                sonarMaterial.SetColor(SpeakerTintProp, SonarGold);
                sonarImage.material = sonarMaterial;
            }
            else
            {
                sonarImage.color = new Color(0.42f, 0.92f, 0.98f, 0.35f);
            }
            sonarGo.SetActive(false);

            // 2. Floating wall-proximity prompt pill (offset slightly above door [E] prompt)
            var promptPanel = Panel("Eavesdrop Prompt", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(360f, 38f), DarkGlass, true);
            ((RoundedPanel)promptPanel).CornerRadius = 19f;
            ((RoundedPanel)promptPanel).SetBorder(new Color(0.52f, 0.92f, 0.98f, 0.55f), 1.2f);
            promptPanel.raycastTarget = false;
            promptRect = promptPanel.rectTransform;
            promptGroup = promptPanel.gameObject.AddComponent<CanvasGroup>();
            promptGroup.blocksRaycasts = false;
            promptGroup.alpha = 0f;
            promptLabel = Label("Prompt Text", promptRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(342f, 28f),
                "", 15f, new Color(0.92f, 0.98f, 1f, 0.98f), TextAlignmentOptions.Center);
            promptLabel.richText = false;
            promptRect.gameObject.SetActive(false);

            // 3. Bottom-center acoustic listening card (streams overheard secret A2A lines)
            var listenPanel = Panel("Eavesdrop Subtitle Card", root, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 44f), new Vector2(760f, 168f), new Color(0.04f, 0.08f, 0.14f, 0.94f), true);
            ((RoundedPanel)listenPanel).CornerRadius = 22f;
            ((RoundedPanel)listenPanel).SetBorder(new Color(0.98f, 0.82f, 0.42f, 0.58f), 1.4f);
            panelRect = listenPanel.rectTransform;
            panelRect.pivot = new Vector2(0.5f, 0f);
            panelGroup = listenPanel.gameObject.AddComponent<CanvasGroup>();
            panelGroup.alpha = 0f;

            // Mini live equalizer bars top-left
            var eqRoot = Rect("EQ Bars", panelRect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -24f), new Vector2(46f, 20f));
            eqRoot.pivot = new Vector2(0f, 0.5f);
            for (int i = 0; i < 6; i++)
            {
                var barGo = new GameObject("Bar" + i, typeof(RectTransform), typeof(Image));
                barGo.transform.SetParent(eqRoot, false);
                var rt = barGo.GetComponent<RectTransform>();
                rt.anchorMin = rt.anchorMax = new Vector2(0f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = new Vector2(4f + i * 7f, 0f);
                rt.sizeDelta = new Vector2(4f, 8f);
                var img = barGo.GetComponent<Image>();
                img.color = SonarGold;
                img.raycastTarget = false;
                eqBars.Add(img);
            }

            panelHeader = Label("Header", panelRect, new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(80f, -24f), new Vector2(656f, 24f),
                "", 14f, SonarGold, TextAlignmentOptions.MidlineLeft);
            panelHeader.richText = false;

            panelSpeaker = Label("Speaker", panelRect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -44f), new Vector2(712f, 26f),
                "", 16f, new Color(0.75f, 0.92f, 0.98f, 0.98f), TextAlignmentOptions.MidlineLeft);
            panelSpeaker.richText = false;

            panelBody = Label("Body", panelRect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -74f), new Vector2(712f, 58f),
                "", 20f, new Color(0.97f, 0.98f, 1f, 1f), TextAlignmentOptions.TopLeft);
            panelBody.textWrappingMode = TextWrappingModes.Normal;
            panelBody.richText = false;

            panelFooter = Label("Footer", panelRect, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f, 12f), new Vector2(712f, 22f),
                "Esc 悄悄退开", 13f, new Color(0.76f, 0.84f, 0.93f, 0.85f), TextAlignmentOptions.MidlineRight);
            panelFooter.richText = false;

            panelRect.gameObject.SetActive(false);
        }

        void Update()
        {
            bool hideForScreenshot = PhotoCaptureService.Instance != null && PhotoCaptureService.Instance.IsCapturing;
            if (canvas != null) canvas.enabled = !hideForScreenshot;

            if (session == null || !session.IsReady || session.IsAtTitle || WorldDirector.Instance == null || WorldDirector.Instance.IsTransitioning || NativeLiveHost.IsActive)
            {
                FadeOutAmbient();
                return;
            }

            if (listening)
            {
                if (GameInput.Pressed(Key.Escape)) cancelRequested = true;
                if (GameInput.Pressed(Key.Space) || GameInput.Pressed(Key.Q) || GameInput.Pressed(Key.Enter)) advanceRequested = true;
                UpdateSonarVisuals(1f, true);
                AnimateEqualizer();
                return;
            }

            bool blocked = session.InputBlocked || (GameUI.Instance?.HasOverlay ?? false) || (PhotoCaptureService.Instance?.ViewfinderOpen ?? false);
            if (blocked)
            {
                FadeOutAmbient();
                return;
            }

            if (Time.unscaledTime >= nextScanAt)
            {
                nextScanAt = Time.unscaledTime + 0.25f;
                RefreshNearestOccupiedDoor();
            }

            if (activeDoor == null || !activeDoor.gameObject.activeInHierarchy || WorldDirector.Instance.Player == null)
            {
                FadeOutAmbient();
                return;
            }

            float dist = Vector2.Distance(WorldDirector.Instance.Player.position, activeDoor.transform.position);
            if (dist > DetectRadius)
            {
                FadeOutAmbient();
                return;
            }

            float proximity = Mathf.Clamp01(1f - (dist - 1.4f) / (DetectRadius - 1.4f));
            UpdateSonarVisuals(proximity, false);
            AmbientAudio.Instance?.SetWallMurmur(proximity * 0.72f);

            bool showPrompt = dist <= PromptRadius;
            UpdatePrompt(showPrompt, activeDoor);

            if (showPrompt && GameInput.Pressed(Key.Q))
            {
                StartEavesdrop(activeDoor, activeActors.ToArray());
            }
        }

        void RefreshNearestOccupiedDoor()
        {
            activeDoor = null;
            activeActors.Clear();
            var spawner = session?.Memory?.Spawner;
            var world = WorldDirector.Instance;
            if (spawner == null || world == null || world.Player == null) return;

            float bestDist = DetectRadius;
            foreach (var item in world.Interactables)
            {
                if (item == null || !item.isDoor || !item.enabled || !item.gameObject.activeInHierarchy) continue;
                if (!IsIndoorRoom(item.destination)) continue;
                float dist = Vector2.Distance(world.Player.position, item.transform.position);
                if (dist > bestDist) continue;
                var occupants = spawner.GetActorsActuallyInPlace(item.destination);
                if (occupants == null || occupants.Count < 2) continue;
                bestDist = dist;
                activeDoor = item;
                activeActors.Clear();
                activeActors.AddRange(occupants);
            }
        }

        void FadeOutAmbient()
        {
            sonarIntensity = Mathf.MoveTowards(sonarIntensity, 0f, Time.unscaledDeltaTime * 3.5f);
            listenBlend = Mathf.MoveTowards(listenBlend, 0f, Time.unscaledDeltaTime * 4f);
            if (sonarMaterial != null)
            {
                sonarMaterial.SetFloat(IntensityProp, sonarIntensity);
                sonarMaterial.SetFloat(ListeningProp, listenBlend);
                sonarMaterial.SetFloat(UnscaledTimeProp, Time.unscaledTime);
            }
            if (sonarRect != null && sonarIntensity <= 0.01f && sonarRect.gameObject.activeSelf)
                sonarRect.gameObject.SetActive(false);
            if (promptRect != null && promptRect.gameObject.activeSelf)
                promptRect.gameObject.SetActive(false);
            if (AmbientAudio.Instance != null) AmbientAudio.Instance.SetWallMurmur(0f);
        }

        void UpdateSonarVisuals(float targetIntensity, bool isListening)
        {
            if (activeDoor == null) return;
            var cam = Camera.main;
            if (cam == null) return;

            sonarIntensity = Mathf.MoveTowards(sonarIntensity, targetIntensity, Time.unscaledDeltaTime * 3.2f);
            listenBlend = Mathf.MoveTowards(listenBlend, isListening ? 1f : 0f, Time.unscaledDeltaTime * 4.5f);

            Vector3 worldPos = activeDoor.transform.position + new Vector3(0f, 1.55f, 0f);
            Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
            if (screenPos.z < 0f || sonarIntensity <= 0.01f)
            {
                sonarRect.gameObject.SetActive(false);
                return;
            }

            if (!sonarRect.gameObject.activeSelf) sonarRect.gameObject.SetActive(true);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screenPos, null, out var localPoint);
            sonarRect.anchoredPosition = localPoint;
            float baseSize = Mathf.Lerp(175f, 305f, listenBlend);
            float pulse = 1f + Mathf.Sin(Time.unscaledTime * (isListening ? 4.2f : 2.1f)) * 0.045f;
            sonarRect.sizeDelta = new Vector2(baseSize * pulse, baseSize * pulse);

            if (sonarMaterial != null)
            {
                sonarMaterial.SetFloat(IntensityProp, sonarIntensity);
                sonarMaterial.SetFloat(ListeningProp, listenBlend);
                sonarMaterial.SetFloat(VoiceEnergyProp, isListening ? voiceEnergy : 0.28f + 0.14f * Mathf.Sin(Time.unscaledTime * 3.1f));
                sonarMaterial.SetColor(SpeakerTintProp, speakerTint);
                sonarMaterial.SetFloat(UnscaledTimeProp, Time.unscaledTime);
            }
        }

        void UpdatePrompt(bool visible, Interactable door)
        {
            if (!visible || door == null)
            {
                if (promptRect.gameObject.activeSelf) promptRect.gameObject.SetActive(false);
                return;
            }
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 worldPos = door.transform.position + new Vector3(0f, 3.65f, 0f);
            Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
            if (screenPos.z < 0f) { promptRect.gameObject.SetActive(false); return; }

            if (!promptRect.gameObject.activeSelf) promptRect.gameObject.SetActive(true);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screenPos, null, out var localPoint);
            promptRect.anchoredPosition = localPoint;
            promptGroup.alpha = Mathf.MoveTowards(promptGroup.alpha, 1f, Time.unscaledDeltaTime * 7f);

            string roomName = GameUI.PlaceName(door.destination);
            string slotKey = $"{session.State.day}:{session.State.period}:{door.destination}";
            bool alreadyHeard = recordedSlots.Contains(slotKey);
            promptLabel.text = alreadyHeard
                ? $"[Q] 再次贴墙倾听 · {roomName}（已录音）"
                : $"[Q] 贴墙偷听 · {roomName}内隐约传来交谈声";
        }

        void AnimateEqualizer()
        {
            float t = Time.unscaledTime;
            for (int i = 0; i < eqBars.Count; i++)
            {
                float amp = 5f + (15f * voiceEnergy) * (0.35f + 0.65f * Mathf.Abs(Mathf.Sin(t * (5.5f + i * 1.7f) + i * 0.9f)));
                var rt = eqBars[i].rectTransform;
                rt.sizeDelta = new Vector2(4f, amp);
                eqBars[i].color = Color.Lerp(SonarGold, speakerTint, 0.5f);
            }
        }

        void StartEavesdrop(Interactable door, string[] occupants)
        {
            if (listening || door == null || occupants == null || occupants.Length < 2) return;
            if (session?.Memory?.Client == null)
            {
                session?.Story?.Notify("记忆服务尚未连接，暂时无法听清门后对话。");
                return;
            }
            if (listenRoutine != null) StopCoroutine(listenRoutine);
            listenRoutine = StartCoroutine(EavesdropRoutine(door, occupants));
        }

        void StopListeningImmediate()
        {
            if (listenRoutine != null) { StopCoroutine(listenRoutine); listenRoutine = null; }
            listening = false;
            cancelRequested = false;
            advanceRequested = false;
            if (panelRect != null) panelRect.gameObject.SetActive(false);
            AmbientAudio.Instance?.SetWallMurmur(0f);
        }

        IEnumerator EavesdropRoutine(Interactable door, string[] occupants)
        {
            listening = true;
            cancelRequested = false;
            advanceRequested = false;
            voiceEnergy = 0.35f;
            speakerTint = SonarGold;
            if (promptRect != null) promptRect.gameObject.SetActive(false);

            string roomName = GameUI.PlaceName(door.destination);
            string locationId = SevenCharacterCatalog.Location(door.destination, 0f, occupants[0]);

            panelRect.gameObject.SetActive(true);
            panelGroup.alpha = 1f;
            panelHeader.text = $"[声波透视 · 隔墙窃听]  {roomName}门外";
            panelSpeaker.text = "贴近墙面，正在捕捉门后压低的交谈声…";
            panelBody.text = "……（门板后隐约传来两道低声交谈）";
            panelFooter.text = "Esc 悄悄退开";
            AmbientAudio.Instance?.SetWallMurmur(0.95f);

            bool done = false;
            MemoryReply reply = null;
            string error = null;
            session.Memory.Client.PostEavesdrop(door.destination, locationId, occupants,
                r => { reply = r; done = true; },
                e => { error = e; done = true; });

            while (!done && !cancelRequested)
            {
                voiceEnergy = 0.25f + 0.22f * Mathf.Sin(Time.unscaledTime * 5.2f);
                yield return null;
            }

            if (cancelRequested)
            {
                FinishListening();
                yield break;
            }

            if (error != null || reply == null || reply.eavesdrop == null)
            {
                panelSpeaker.text = "门后信号模糊";
                panelBody.text = string.IsNullOrEmpty(error) ? "隔墙太厚，没能听清他们在说什么。" : error;
                panelFooter.text = "按 Space / Esc 退开";
                yield return WaitForDismiss(4.5f);
                FinishListening();
                yield break;
            }

            var data = reply.eavesdrop;
            bool heard = (bool?)data["heard"] ?? false;
            var linesArr = data["lines"] as JArray;
            if (!heard || linesArr == null || linesArr.Count == 0)
            {
                panelSpeaker.text = "门内恢复安静";
                panelBody.text = "刚才似乎听见动静，但这会儿门后已经没人说话了。";
                panelFooter.text = "按 Space / Esc 退开";
                yield return WaitForDismiss(3.5f);
                FinishListening();
                yield break;
            }

            string title = (string)data["title"] ?? (roomName + "门后的低声交谈");
            string summary = (string)data["summary"] ?? "";
            string transcript = (string)data["transcript"] ?? "";
            string recId = (string)data["id"] ?? ("rec_" + Guid.NewGuid().ToString("N").Substring(0, 10));
            float tensionImpact = (float?)data["tensionImpact"] ?? 0.14f;
            var actorIds = (data["actors"] as JArray)?.Select(t => (string)t).Where(s => !string.IsNullOrEmpty(s)).ToArray() ?? occupants;

            panelHeader.text = $"[声波透视 · 隔墙录音中]  {roomName} · {title}";

            // Stream each overheard line with muffled voice ticks and per-speaker accent color
            for (int i = 0; i < linesArr.Count && !cancelRequested; i++)
            {
                var lineObj = linesArr[i] as JObject;
                if (lineObj == null) continue;
                string spId = (string)lineObj["speakerId"] ?? "";
                string spName = (string)lineObj["speakerName"] ?? SevenCharacterCatalog.Name(spId);
                string text = (string)lineObj["text"] ?? "";
                var ch = SevenCharacterCatalog.Find(spId);
                speakerTint = ch != null ? ch.Accent : SonarGold;
                panelSpeaker.color = Color.Lerp(speakerTint, Color.white, 0.28f);
                panelSpeaker.text = $"{spName}（门内低声 · {i + 1}/{linesArr.Count}）";
                panelFooter.text = i < linesArr.Count - 1 ? "Space 下一句  ·  Esc 悄悄退开" : "Space 收起并保存录音  ·  Esc 悄悄退开";

                float pitch = (i % 2 == 0) ? 0.92f : 1.12f;
                advanceRequested = false;
                float elapsed = 0f;
                float nextTickAt = 0f;
                float typeDuration = Mathf.Clamp(text.Length * 0.045f, 0.6f, 2.8f);
                while (!cancelRequested && !advanceRequested && elapsed < typeDuration)
                {
                    elapsed += Time.unscaledDeltaTime;
                    int chars = Mathf.Clamp(Mathf.CeilToInt(text.Length * (elapsed / typeDuration)), 1, text.Length);
                    panelBody.text = "「" + text.Substring(0, chars) + "」";
                    voiceEnergy = 0.65f + 0.35f * Mathf.Sin(Time.unscaledTime * 16f);
                    if (elapsed >= nextTickAt)
                    {
                        nextTickAt = elapsed + 0.14f;
                        AmbientAudio.Instance?.PlayMurmurTick(pitch + UnityEngine.Random.Range(-0.06f, 0.06f));
                    }
                    yield return null;
                }
                if (cancelRequested) break;
                panelBody.text = "「" + text + "」";
                voiceEnergy = 0.22f;

                // Hold briefly for reading unless player taps Space/Q to advance
                advanceRequested = false;
                float holdUntil = Time.unscaledTime + Mathf.Clamp(1.6f + text.Length * 0.06f, 2.4f, 5.2f);
                while (!cancelRequested && !advanceRequested && Time.unscaledTime < holdUntil)
                    yield return null;
            }

            if (!cancelRequested)
            {
                // Persist genuine overheard recording into PhoneSaveState.recordings
                SaveRecording(recId, title, door.destination, summary, transcript, actorIds);
                recordedSlots.Add($"{session.State.day}:{session.State.period}:{door.destination}");

                if (tensionImpact >= 0.14f)
                {
                    WorldTensionDirector.Instance?.TriggerAnomalyPulse(tensionImpact, AnomalyPulseKind.SignalSpike, "AUDIO TAP  //  WALL LEAK");
                }

                panelSpeaker.color = SonarGold;
                panelSpeaker.text = $"★ 已保存至「手机相册 · 物证 · 隔墙录音」：{title}";
                panelBody.text = string.IsNullOrEmpty(summary)
                    ? "对话已悄悄录下，你可以在与 NPC 交谈时点击左下角相册按钮当面质证。"
                    : summary + "\n（已在对话发图面板中解锁：可向相关岛民当面播放质证）";
                panelFooter.text = "按 Space / Q / Esc 悄悄退开";
                yield return WaitForDismiss(6.5f);
            }

            FinishListening();
        }

        IEnumerator WaitForDismiss(float maxSeconds)
        {
            advanceRequested = false;
            float until = Time.unscaledTime + maxSeconds;
            while (!cancelRequested && !advanceRequested && Time.unscaledTime < until)
            {
                voiceEnergy = 0.18f;
                yield return null;
            }
        }

        void SaveRecording(string id, string title, PlaceId roomPlace, string summary, string transcript, string[] actorIds)
        {
            if (session?.State?.phone == null) return;
            session.State.phone.Sanitize();
            session.State.phone.recordings.RemoveAll(r => r != null && r.id == id);
            session.State.phone.recordings.Add(new PhoneSavedRecording
            {
                id = id,
                title = title,
                place = session.CurrentPlace.ToString(),
                roomPlace = roomPlace.ToString(),
                summary = summary,
                transcript = transcript,
                actorIds = actorIds ?? Array.Empty<string>(),
                day = session.State.day,
                period = session.State.period,
                capturedUtc = DateTime.UtcNow.ToString("O")
            });
            session.Save();
            session.NotifyChanged();
            session.Story?.Notify($"★ 录下隔墙密谈「{title}」· 可在对话中出示质证");
        }

        void FinishListening()
        {
            listening = false;
            cancelRequested = false;
            advanceRequested = false;
            listenRoutine = null;
            if (panelRect != null) panelRect.gameObject.SetActive(false);
            AmbientAudio.Instance?.SetWallMurmur(0f);
            nextScanAt = 0f;
        }
    }
}
