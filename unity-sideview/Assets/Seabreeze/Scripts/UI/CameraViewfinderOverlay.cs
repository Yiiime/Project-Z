using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Seabreeze.UIPrimitives;

namespace Seabreeze
{
    /// <summary>
    /// Sleek detective viewfinder (toggle with C) + shutter flash + bottom-left Polaroid capture toast.
    /// Automatically hides all chrome for the exact screenshot frame so saved PNGs stay spotless.
    /// </summary>
    public sealed class CameraViewfinderOverlay : MonoBehaviour
    {
        static readonly Color Gold = new Color(0.95f, 0.80f, 0.42f, 0.96f);
        static readonly Color Cyan = new Color(0.52f, 0.92f, 0.96f, 0.88f);
        static readonly Color MutedDone = new Color(0.68f, 0.86f, 0.78f, 0.80f);
        static readonly Color DarkGlass = new Color(0.04f, 0.08f, 0.14f, 0.86f);

        sealed class TargetBracket
        {
            public RectTransform Root;
            public Image Border;
            public TextMeshProUGUI Label;
        }

        GameSession session;
        PhotoCaptureService captureService;
        Canvas canvas;
        RectTransform root, viewfinderRoot, bracketLayer, polaroidRoot;
        CanvasGroup flashGroup, polaroidGroup;
        Image polaroidPhotoImage;
        PhotoImageView polaroidLoader;
        TextMeshProUGUI viewfinderHint, viewfinderCount, polaroidBadge, polaroidTitle, polaroidSub;
        readonly List<TargetBracket> brackets = new List<TargetBracket>();

        bool viewfinderOpen;
        bool hiddenForShutter;
        float flashAlpha;
        float polaroidUntil;

        public bool IsOpen => viewfinderOpen;

        public void Initialize(GameSession owner, PhotoCaptureService service)
        {
            session = owner;
            captureService = service;
            BuildUI();
        }

        void BuildUI()
        {
            var go = new GameObject("Camera Viewfinder Overlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 145; // Above world/glitch (140), below Dialogue (150) & QuickVerify (2600)
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = Style.ReferenceResolution;
            scaler.matchWidthOrHeight = 0.5f;
            root = (RectTransform)go.transform;

            // 1. Viewfinder chrome layer
            viewfinderRoot = Stretch("Viewfinder Chrome", root, Vector2.zero, Vector2.zero);
            bracketLayer = Stretch("Target Brackets", viewfinderRoot, Vector2.zero, Vector2.zero);

            // Four subtle corner L-guides
            BuildCornerGuide(viewfinderRoot, new Vector2(0, 1), new Vector2(46, -46), 1, -1);
            BuildCornerGuide(viewfinderRoot, new Vector2(1, 1), new Vector2(-46, -46), -1, -1);
            BuildCornerGuide(viewfinderRoot, new Vector2(0, 0), new Vector2(46, 46), 1, 1);
            BuildCornerGuide(viewfinderRoot, new Vector2(1, 0), new Vector2(-46, 46), -1, 1);

            // Top viewfinder status bar
            var topBar = Panel("Viewfinder Top Bar", viewfinderRoot, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -34f), new Vector2(640f, 44f), DarkGlass, true);
            ((RoundedPanel)topBar).CornerRadius = 22f;
            ((RoundedPanel)topBar).SetBorder(new Color(0.85f, 0.92f, 1f, 0.28f), 1f);
            topBar.raycastTarget = false;
            viewfinderCount = Label("Target Count", topBar.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(600f, 32f),
                "[取景器] 侦探取景器 · 移动镜头对准线索或人物", 17f, new Color(0.95f, 0.97f, 1f, 0.96f), TextAlignmentOptions.Center);
            viewfinderCount.richText = false;

            // Bottom shutter bar
            var botBar = Panel("Viewfinder Bottom Bar", viewfinderRoot, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 36f), new Vector2(680f, 52f), DarkGlass, true);
            ((RoundedPanel)botBar).CornerRadius = 26f;
            ((RoundedPanel)botBar).SetBorder(new Color(0.85f, 0.92f, 1f, 0.26f), 1f);
            viewfinderHint = Label("Shutter Hint", botBar.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(22f, 0f), new Vector2(430f, 34f),
                "Space / P 咔嚓取证    ·    C / Esc 收起取景器", 16f, new Color(0.88f, 0.93f, 1f, 0.9f), TextAlignmentOptions.MidlineLeft);
            viewfinderHint.richText = false;

            var snapBg = Panel("Snap Evidence", botBar.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(132f, 38f), new Color(0.95f, 0.78f, 0.36f, 0.92f), true);
            ((RoundedPanel)snapBg).CornerRadius = 19f;
            var snapBtn = snapBg.gameObject.AddComponent<Button>();
            snapBtn.targetGraphic = snapBg;
            snapBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            snapBtn.onClick.AddListener(() => captureService?.Capture());
            var snapLbl = Label("SnapLabel", snapBg.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(124f, 30f), "咔嚓拍摄", 16f, new Color(0.08f, 0.07f, 0.04f, 1f), TextAlignmentOptions.Center);
            snapLbl.richText = false;
            viewfinderRoot.gameObject.SetActive(false);

            // 2. Polaroid instant capture preview toast (bottom-left)
            var polPanel = Panel("Polaroid Toast", root, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(30f, 32f), new Vector2(336f, 258f), new Color(0.06f, 0.10f, 0.17f, 0.94f), true);
            ((RoundedPanel)polPanel).CornerRadius = 18f;
            ((RoundedPanel)polPanel).SetBorder(new Color(0.95f, 0.83f, 0.52f, 0.48f), 1.2f);
            polPanel.raycastTarget = false;
            polaroidRoot = polPanel.rectTransform;
            polaroidGroup = polPanel.gameObject.AddComponent<CanvasGroup>();
            polaroidGroup.blocksRaycasts = false;
            polaroidGroup.interactable = false;

            var picBox = Rect("Polaroid Photo", polaroidRoot, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(312f, 164f));
            picBox.pivot = new Vector2(0.5f, 1f);
            polaroidPhotoImage = picBox.gameObject.AddComponent<Image>();
            polaroidPhotoImage.color = new Color(0.08f, 0.12f, 0.18f, 0.8f);
            polaroidPhotoImage.raycastTarget = false;
            polaroidLoader = picBox.gameObject.AddComponent<PhotoImageView>();

            polaroidBadge = Label("Polaroid Badge", polaroidRoot, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(16f, 56f), new Vector2(304f, 22f), "", 13f, Gold);
            polaroidBadge.richText = false;
            polaroidTitle = Label("Polaroid Title", polaroidRoot, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(16f, 32f), new Vector2(304f, 26f), "", 17f, new Color(0.96f, 0.97f, 1f, 1f));
            polaroidTitle.overflowMode = TextOverflowModes.Ellipsis;
            polaroidTitle.richText = false;
            polaroidSub = Label("Polaroid Sub", polaroidRoot, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(16f, 10f), new Vector2(304f, 20f), "", 12.5f, new Color(0.75f, 0.83f, 0.92f, 0.88f));
            polaroidSub.richText = false;
            polaroidRoot.gameObject.SetActive(false);

            // 3. White shutter flash layer
            var flashRect = Stretch("Shutter Flash", root, Vector2.zero, Vector2.zero);
            var flashImg = flashRect.gameObject.AddComponent<Image>();
            flashImg.color = Color.white;
            flashImg.raycastTarget = false;
            flashGroup = flashRect.gameObject.AddComponent<CanvasGroup>();
            flashGroup.alpha = 0f;
            flashGroup.blocksRaycasts = false;
            flashGroup.interactable = false;
        }

        static void BuildCornerGuide(RectTransform parent, Vector2 anchor, Vector2 pos, float dirX, float dirY)
        {
            var color = new Color(0.92f, 0.96f, 1f, 0.62f);
            var h = Line(parent, anchor, anchor, pos, new Vector2(38f, 2.5f), color);
            h.rectTransform.pivot = new Vector2(dirX > 0 ? 0f : 1f, 0.5f);
            var v = Line(parent, anchor, anchor, pos, new Vector2(2.5f, 38f), color);
            v.rectTransform.pivot = new Vector2(0.5f, dirY > 0 ? 0f : 1f);
        }

        public void SetOpen(bool open)
        {
            if (open && (session == null || session.IsAtTitle || session.InputBlocked || (GameUI.Instance?.HasOverlay ?? false) || NativeLiveHost.IsActive))
                open = false;
            viewfinderOpen = open;
            if (viewfinderRoot != null) viewfinderRoot.gameObject.SetActive(open && !hiddenForShutter);
            if (!open) ClearBrackets();
        }

        public void SetHiddenForShutter(bool hidden)
        {
            hiddenForShutter = hidden;
            if (canvas != null) canvas.enabled = !hidden;
        }

        public void ShowCaptureFeedback(PhoneSavedPhoto photo, string thumbPath)
        {
            flashAlpha = 0.72f;
            if (photo == null || polaroidRoot == null) return;
            polaroidUntil = Time.unscaledTime + (photo.isEvidence ? 4.2f : 2.8f);
            polaroidLoader?.Load(thumbPath);
            if (polaroidBadge != null)
            {
                polaroidBadge.text = photo.isEvidence ? "★ 已收录关键物证" : "照片已存入相册";
                polaroidBadge.color = photo.isEvidence ? Gold : Cyan;
            }
            if (polaroidTitle != null)
                polaroidTitle.text = photo.isEvidence && !string.IsNullOrEmpty(photo.evidenceTitle) ? photo.evidenceTitle : (photo.title ?? "留住这一刻");
            if (polaroidSub != null)
                polaroidSub.text = photo.isEvidence ? "对话时点相册图标可直接出示 · Tab 查看相册" : "Tab 打开手机相册查看 · 对话时亦可发送";
            polaroidRoot.gameObject.SetActive(true);
            polaroidGroup.alpha = 1f;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;

            // Shutter flash decay
            if (flashAlpha > 0f && flashGroup != null)
            {
                flashAlpha = Mathf.MoveTowards(flashAlpha, 0f, dt * 4.5f);
                flashGroup.alpha = flashAlpha;
            }

            // Polaroid toast decay
            if (polaroidRoot != null && polaroidRoot.gameObject.activeSelf)
            {
                float remain = polaroidUntil - Time.unscaledTime;
                if (remain <= 0f || (session != null && (session.IsAtTitle || NativeLiveHost.IsActive)))
                {
                    polaroidRoot.gameObject.SetActive(false);
                }
                else
                {
                    polaroidGroup.alpha = remain < 0.55f ? Mathf.Clamp01(remain / 0.55f) : 1f;
                }
            }

            // Auto-close viewfinder if overlay / dialogue / transition opens
            if (viewfinderOpen)
            {
                if (session == null || session.IsAtTitle || session.InputBlocked ||
                    (GameUI.Instance?.HasOverlay ?? false) || (WorldDirector.Instance?.IsTransitioning ?? false) || NativeLiveHost.IsActive)
                {
                    SetOpen(false);
                    return;
                }
                UpdateTargetBrackets();
            }
        }

        void UpdateTargetBrackets()
        {
            var targets = EvidenceCatalog.ScanVisibleTargets(session, WorldDirector.Instance);
            EnsureBracketPool(targets.Count);

            int clueCount = 0;
            int actorCount = 0;
            Vector2 canvasSize = root.rect.size;
            for (int i = 0; i < brackets.Count; i++)
            {
                var b = brackets[i];
                if (i >= targets.Count)
                {
                    b.Root.gameObject.SetActive(false);
                    continue;
                }
                var t = targets[i];
                if (t.IsActor) actorCount++; else clueCount++;

                b.Root.gameObject.SetActive(true);
                float px = (t.ViewportPoint.x - 0.5f) * canvasSize.x;
                float py = (t.ViewportPoint.y - 0.5f) * canvasSize.y;
                b.Root.anchoredPosition = new Vector2(px, py);
                b.Root.sizeDelta = t.IsActor ? new Vector2(138f, 186f) : new Vector2(166f, 118f);

                Color accent = t.IsActor ? Cyan : (t.AlreadyCollected ? MutedDone : Gold);
                if (b.Border is RoundedPanel rp) rp.SetBorder(accent, t.HighImpact ? 2.2f : 1.5f);
                string tag = t.IsActor
                    ? "· " + t.Label
                    : (t.AlreadyCollected ? "✓ " + t.Label : "★ " + t.Label);
                b.Label.text = tag;
                b.Label.color = accent;
            }

            if (viewfinderCount != null)
            {
                if (clueCount > 0)
                    viewfinderCount.text = $"★ 镜头锁定 {clueCount} 处可取证线索" + (actorCount > 0 ? $" · {actorCount} 位岛民在画" : "") + " · 按 Space / P 拍摄";
                else if (actorCount >= 2)
                    viewfinderCount.text = $"★ 镜头锁定 {actorCount} 位岛民同框画面 · 按 Space / P 抓拍取证";
                else if (actorCount == 1)
                    viewfinderCount.text = "已对准 1 位岛民 · 按 Space / P 留影";
                else
                    viewfinderCount.text = "侦探取景器 · 走近花材台/储物柜/设备台或岛民自动锁定";
            }
        }

        void EnsureBracketPool(int count)
        {
            while (brackets.Count < count)
            {
                var frame = Panel("Evidence Bracket " + brackets.Count, bracketLayer, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(150f, 120f), new Color(0.04f, 0.09f, 0.15f, 0.14f), true);
                ((RoundedPanel)frame).CornerRadius = 12f;
                ((RoundedPanel)frame).SetBorder(Gold, 1.8f);
                frame.raycastTarget = false;

                var lblBg = Panel("Bracket Tag", frame.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 8f), new Vector2(240f, 28f), DarkGlass, true);
                lblBg.rectTransform.pivot = new Vector2(0.5f, 0f);
                ((RoundedPanel)lblBg).CornerRadius = 10f;
                ((RoundedPanel)lblBg).SetBorder(new Color(1f, 1f, 1f, 0.18f), 0.8f);
                lblBg.raycastTarget = false;

                var lbl = Label("Bracket Label", lblBg.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(228f, 24f), "", 14f, Gold, TextAlignmentOptions.Center);
                lbl.richText = false;
                lbl.overflowMode = TextOverflowModes.Ellipsis;

                brackets.Add(new TargetBracket { Root = frame.rectTransform, Border = frame, Label = lbl });
            }
        }

        void ClearBrackets()
        {
            foreach (var b in brackets)
                if (b?.Root != null) b.Root.gameObject.SetActive(false);
        }
    }
}
