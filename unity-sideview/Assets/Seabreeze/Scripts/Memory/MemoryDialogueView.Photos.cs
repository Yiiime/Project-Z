using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Seabreeze.UIPrimitives;

namespace Seabreeze
{
    /// <summary>
    /// Pillar 2 Dialogue Photo & Recording Evidence UI + In-Chat Image Rendering + HD Lightbox.
    /// Players can open the frosted photo/evidence drawer right from the conversation bar,
    /// attach any captured photo (or eavesdropped wall recording), preview it before sending,
    /// render real PNG thumbnails directly inside chat bubbles, and tap any photo to inspect fullscreen.
    /// </summary>
    public sealed partial class MemoryDialogueView
    {
        static readonly Color EvidenceGold = new Color(0.95f, 0.78f, 0.36f, 1f);
        static readonly Color EvidenceGoldBg = new Color(0.14f, 0.11f, 0.05f, 0.88f);
        static readonly Color AcousticTeal = new Color(0.48f, 0.90f, 0.86f, 1f);
        static readonly Color PickerGlass = new Color(0.055f, 0.088f, 0.145f, 0.94f);
        static readonly Color PickerCardBg = new Color(0.11f, 0.16f, 0.25f, 0.88f);
        static readonly Color PickerTabActive = new Color(0.32f, 0.36f, 0.56f, 0.96f);
        static readonly Color PickerTabIdle = new Color(0.16f, 0.22f, 0.34f, 0.86f);

        Image attachSurface;
        Button attachButton;
        Image attachIcon;
        RectTransform attachBadge;
        TextMeshProUGUI attachBadgeText;

        RectTransform pendingStrip;
        Image pendingThumbImg;
        PhotoImageView pendingThumbLoader;
        TextMeshProUGUI pendingTitleText, pendingSubText;

        RectTransform pickerPanel, pickerContent;
        ScrollRect pickerScroll;
        string pickerFilter = "all"; // all | evidence | recordings
        bool pickerOpen;

        GameObject dialogueLightbox;
        PhoneSavedPhoto pendingPhoto;
        PhoneSavedRecording pendingRecording;

        public bool HasPendingAttachment => pendingPhoto != null || pendingRecording != null;
        public bool PhotoPickerOpen => pickerOpen;
        public bool DialogueLightboxOpen => dialogueLightbox != null;

        void BuildPhotoControls(RectTransform dock)
        {
            // Left circular frosted-glass button inside replySurface using FinalKit "album" icon
            attachSurface = Panel("发送照片", dock, new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(14, 0), new Vector2(48, 48), new Color(1, 1, 1, .28f), true);
            ((RoundedPanel)attachSurface).CornerRadius = 24;
            ((RoundedPanel)attachSurface).SetBorder(new Color(1, 1, 1, .4f), 1);
            attachButton = attachSurface.gameObject.AddComponent<Button>();
            attachButton.targetGraphic = attachSurface;
            attachButton.navigation = new Navigation { mode = Navigation.Mode.None };
            attachButton.onClick.AddListener(TogglePhotoPicker);
            attachIcon = FinalKitAssets.Icon("album", attachSurface.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(22, 22));
            attachIcon.color = BubbleInk;

            // Evidence count pill dot on top-right of the button
            var badgeImg = Panel("Attach badge", attachSurface.transform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(4, 4), new Vector2(20, 20), EvidenceGold, true);
            ((RoundedPanel)badgeImg).CornerRadius = 10;
            badgeImg.raycastTarget = false;
            attachBadge = badgeImg.rectTransform;
            attachBadgeText = Label("Badge count", attachBadge, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(20, 20), "", 11, new Color(.10f, .09f, .06f, 1), TextAlignmentOptions.Center);
            attachBadgeText.richText = false;
            attachBadge.gameObject.SetActive(false);

            // Pending attachment strip hovering just above the input dock
            var strip = Panel("Pending attachment strip", column, Vector2.zero, Vector2.zero, new Vector2(0, 80), new Vector2(0, 68), PickerGlass, true);
            strip.rectTransform.anchorMax = Vector2.right;
            ((RoundedPanel)strip).CornerRadius = 18;
            ((RoundedPanel)strip).SetBorder(new Color(.95f, .80f, .42f, .55f), 1.1f);
            pendingStrip = strip.rectTransform;

            var thumbRt = Rect("Pending thumb", pendingStrip, new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(12, 0), new Vector2(84, 48));
            thumbRt.pivot = new Vector2(0, .5f);
            pendingThumbImg = thumbRt.gameObject.AddComponent<Image>();
            pendingThumbImg.color = new Color(.08f, .12f, .19f, .85f);
            pendingThumbImg.raycastTarget = false;
            pendingThumbLoader = thumbRt.gameObject.AddComponent<PhotoImageView>();

            pendingTitleText = Label("Pending title", pendingStrip, Vector2.up, Vector2.up, Vector2.zero, Vector2.zero, "", 16, Paper);
            pendingTitleText.rectTransform.anchorMin = Vector2.up;
            pendingTitleText.rectTransform.anchorMax = Vector2.one;
            pendingTitleText.rectTransform.offsetMin = new Vector2(108, -36);
            pendingTitleText.rectTransform.offsetMax = new Vector2(-56, -10);
            pendingTitleText.richText = false;
            pendingTitleText.overflowMode = TextOverflowModes.Ellipsis;
            pendingSubText = Label("Pending sub", pendingStrip, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero, "", 13, new Color(.76f, .84f, .94f, .9f));
            pendingSubText.rectTransform.anchorMin = Vector2.zero;
            pendingSubText.rectTransform.anchorMax = Vector2.right;
            pendingSubText.rectTransform.offsetMin = new Vector2(108, 10);
            pendingSubText.rectTransform.offsetMax = new Vector2(-56, 32);
            pendingSubText.richText = false;
            pendingSubText.overflowMode = TextOverflowModes.Ellipsis;

            var clearBg = Panel("Clear attachment", pendingStrip, new Vector2(1, .5f), new Vector2(1, .5f), new Vector2(-12, 0), new Vector2(34, 34), PickerTabIdle, true);
            ((RoundedPanel)clearBg).CornerRadius = 17;
            var clearBtn = clearBg.gameObject.AddComponent<Button>();
            clearBtn.targetGraphic = clearBg;
            clearBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            clearBtn.onClick.AddListener(ClearPendingAttachment);
            var clearLbl = Label("X", clearBg.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(34, 34), "×", 18, Paper, TextAlignmentOptions.Center);
            clearLbl.richText = false;
            pendingStrip.gameObject.SetActive(false);

            // Photo & evidence picker drawer hovering above the input dock
            var picker = Panel("Photo evidence picker", column, Vector2.zero, Vector2.zero, new Vector2(0, 82), new Vector2(0, 356), PickerGlass, true);
            picker.rectTransform.anchorMax = Vector2.right;
            ((RoundedPanel)picker).CornerRadius = 22;
            ((RoundedPanel)picker).SetBorder(new Color(.82f, .89f, 1f, .34f), 1.1f);
            pickerPanel = picker.rectTransform;

            var pickerTitle = Label("Picker title", pickerPanel, Vector2.up, Vector2.up, new Vector2(18, -14), new Vector2(240, 28), "选择照片或物证出示", 18, Paper);
            pickerTitle.richText = false;

            BuildPickerTab(pickerPanel, "Tab all", 18, -48, 96, "全部照片", "all");
            BuildPickerTab(pickerPanel, "Tab evidence", 122, -48, 106, "★ 关键物证", "evidence");
            BuildPickerTab(pickerPanel, "Tab recordings", 236, -48, 106, "隔墙录音", "recordings");

            var closeBg = Panel("Close picker", pickerPanel, Vector2.one, Vector2.one, new Vector2(-14, -12), new Vector2(82, 30), PickerTabIdle, true);
            ((RoundedPanel)closeBg).CornerRadius = 15;
            var closePicker = closeBg.gameObject.AddComponent<Button>();
            closePicker.targetGraphic = closeBg;
            closePicker.navigation = new Navigation { mode = Navigation.Mode.None };
            closePicker.onClick.AddListener(() => SetPhotoPickerOpen(false));
            var closeLbl = Label("CloseLbl", closeBg.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(76, 26), "收起 ×", 14, Paper, TextAlignmentOptions.Center);
            closeLbl.richText = false;

            var scrollVp = Stretch("Picker viewport", pickerPanel, new Vector2(14, 14), new Vector2(-14, -90));
            scrollVp.gameObject.AddComponent<RectMask2D>();
            var vpHit = scrollVp.gameObject.AddComponent<Image>();
            vpHit.color = Color.clear;
            vpHit.raycastTarget = true;
            pickerScroll = scrollVp.gameObject.AddComponent<ScrollRect>();
            pickerScroll.horizontal = false;
            pickerScroll.vertical = true;
            pickerScroll.movementType = ScrollRect.MovementType.Clamped;
            pickerScroll.scrollSensitivity = 32f;
            pickerScroll.viewport = scrollVp;

            pickerContent = Region("Picker content", scrollVp, Vector2.up, Vector2.one);
            pickerContent.pivot = new Vector2(.5f, 1f);
            pickerScroll.content = pickerContent;

            pickerPanel.gameObject.SetActive(false);
        }

        void BuildPickerTab(RectTransform parent, string name, float x, float y, float w, string caption, string filterKey)
        {
            var p = Panel(name, parent, Vector2.up, Vector2.up, new Vector2(x, y), new Vector2(w, 30), PickerTabIdle, true);
            ((RoundedPanel)p).CornerRadius = 15;
            var btn = p.gameObject.AddComponent<Button>();
            btn.targetGraphic = p;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.onClick.AddListener(() => { pickerFilter = filterKey; RebuildPhotoPickerGrid(); });
            var txt = Label("Label", p.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(w - 8, 26), caption, 13.5f, Paper, TextAlignmentOptions.Center);
            txt.richText = false;
        }

        void RefreshAttachBadge()
        {
            if (attachBadge == null || session?.State?.phone == null) return;
            int evidenceCount = session.State.phone.photos.Count(p => p != null && p.isEvidence)
                + (session.State.phone.recordings?.Count ?? 0);
            int totalPhotos = session.State.phone.photos.Count;
            if (evidenceCount > 0)
            {
                attachBadge.gameObject.SetActive(true);
                attachBadgeText.text = evidenceCount > 9 ? "9+" : evidenceCount.ToString();
            }
            else if (totalPhotos > 0)
            {
                attachBadge.gameObject.SetActive(true);
                attachBadgeText.text = totalPhotos > 9 ? "9+" : totalPhotos.ToString();
            }
            else
            {
                attachBadge.gameObject.SetActive(false);
            }
        }

        public void TogglePhotoPicker() => SetPhotoPickerOpen(!pickerOpen);

        public void SetPhotoPickerOpen(bool open)
        {
            if (open && (!PlayerInputReady || ScriptedOpen || (memory?.Conversations?.Sending ?? false))) open = false;
            pickerOpen = open;
            if (pickerPanel != null) pickerPanel.gameObject.SetActive(open);
            if (open)
            {
                pickerPanel.SetAsLastSibling();
                RebuildPhotoPickerGrid();
            }
            UpdatePendingStripPosition();
        }

        void ClearPendingAttachment()
        {
            pendingPhoto = null;
            pendingRecording = null;
            if (pendingStrip != null) pendingStrip.gameObject.SetActive(false);
            if (input?.placeholder is TextMeshProUGUI ph) ph.text = "写下想说的话…";
            UpdatePendingStripPosition();
        }

        void SelectPhotoAttachment(PhoneSavedPhoto photo)
        {
            if (photo == null) return;
            pendingRecording = null;
            pendingPhoto = photo;
            SetPhotoPickerOpen(false);
            if (pendingStrip != null)
            {
                string thumb = PhotoCaptureService.ResolvePath(session?.State?.phone, photo.thumbnailFileName);
                string full = PhotoCaptureService.ResolvePath(session?.State?.phone, photo.fileName);
                pendingThumbImg.color = Color.white;
                if (!pendingThumbLoader.Load(!string.IsNullOrEmpty(thumb) ? thumb : full))
                    pendingThumbImg.color = new Color(.14f, .18f, .26f, .9f);
                pendingTitleText.text = photo.isEvidence && !string.IsNullOrEmpty(photo.evidenceTitle)
                    ? "★ 出示物证：" + photo.evidenceTitle
                    : "出示照片：" + (photo.title ?? "留住这一刻");
                pendingTitleText.color = photo.isEvidence ? EvidenceGold : Paper;
                pendingSubText.text = "可附言说明，或直接按 Enter / 点击发送向对方出示";
                pendingStrip.gameObject.SetActive(true);
                pendingStrip.SetAsLastSibling();
            }
            if (input?.placeholder is TextMeshProUGUI ph) ph.text = "附上一句话，或直接按 Enter 发送照片…";
            input?.ActivateInputField();
            UpdatePendingStripPosition();
        }

        void SelectRecordingAttachment(PhoneSavedRecording rec)
        {
            if (rec == null) return;
            pendingPhoto = null;
            pendingRecording = rec;
            SetPhotoPickerOpen(false);
            if (pendingStrip != null)
            {
                pendingThumbImg.sprite = FinalKitAssets.Sprite("waveform");
                pendingThumbImg.preserveAspect = true;
                pendingThumbImg.color = AcousticTeal;
                pendingTitleText.text = "引用隔墙录音：" + (string.IsNullOrEmpty(rec.title) ? "秘密交谈" : rec.title);
                pendingTitleText.color = AcousticTeal;
                pendingSubText.text = "可附言质询，或直接按 Enter 提及这段偷听到的内容";
                pendingStrip.gameObject.SetActive(true);
                pendingStrip.SetAsLastSibling();
            }
            if (input?.placeholder is TextMeshProUGUI ph) ph.text = "附上一句话，或直接按 Enter 质询这段录音…";
            input?.ActivateInputField();
            UpdatePendingStripPosition();
        }

        void UpdatePendingStripPosition()
        {
            if (playerState == null) return;
            float y = HasPendingAttachment && !pickerOpen ? 154f : 88f;
            playerState.rectTransform.anchoredPosition = new Vector2(5f, y);
        }

        void RebuildPhotoPickerGrid()
        {
            if (pickerContent == null || session?.State?.phone == null) return;
            for (int i = pickerContent.childCount - 1; i >= 0; i--)
                Destroy(pickerContent.GetChild(i).gameObject);

            // Highlight active filter tab
            UpdateTabStyle("Tab all", pickerFilter == "all");
            UpdateTabStyle("Tab evidence", pickerFilter == "evidence");
            UpdateTabStyle("Tab recordings", pickerFilter == "recordings");

            Canvas.ForceUpdateCanvases();
            float areaWidth = Mathf.Max(320f, pickerScroll.viewport.rect.width - 6f);
            float y = 4f;

            if (pickerFilter == "recordings")
            {
                var recs = (session.State.phone.recordings ?? new List<PhoneSavedRecording>()).AsEnumerable().Reverse().ToList();
                if (recs.Count == 0)
                {
                    var empty = Label("No recordings", pickerContent, Vector2.up, Vector2.up, new Vector2(12, -18), new Vector2(areaWidth - 24, 90),
                        "还没有隔墙偷听记录。\n走近有人正在交谈的房间墙边，看到声波圈后按 Q 偷听。", 15, new Color(.78f, .85f, .94f, .86f));
                    empty.richText = false;
                    pickerContent.sizeDelta = new Vector2(0, 140);
                    return;
                }
                foreach (var rec in recs)
                {
                    var chosen = rec;
                    var card = Panel("Rec " + rec.id, pickerContent, Vector2.up, Vector2.up, new Vector2(2, -y), new Vector2(areaWidth - 4, 86), PickerCardBg, true);
                    ((RoundedPanel)card).CornerRadius = 14;
                    ((RoundedPanel)card).SetBorder(new Color(.48f, .90f, .86f, .42f), 1f);
                    var btn = card.gameObject.AddComponent<Button>();
                    btn.targetGraphic = card;
                    btn.navigation = new Navigation { mode = Navigation.Mode.None };
                    btn.onClick.AddListener(() => SelectRecordingAttachment(chosen));
                    var wave = FinalKitAssets.Icon("waveform", card.transform, new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(16, 0), new Vector2(24, 28));
                    wave.color = AcousticTeal;
                    var t = Label("RecTitle", card.transform, Vector2.up, Vector2.up, new Vector2(52, -10), new Vector2(areaWidth - 68, 24),
                        "★ " + (string.IsNullOrEmpty(rec.title) ? "隔墙听见的交谈" : rec.title), 15.5f, AcousticTeal);
                    t.richText = false; t.overflowMode = TextOverflowModes.Ellipsis;
                    var sub = Label("RecSub", card.transform, Vector2.up, Vector2.up, new Vector2(52, -38), new Vector2(areaWidth - 68, 40),
                        rec.summary ?? rec.transcript ?? "", 13f, new Color(.84f, .89f, .96f, .86f));
                    sub.richText = false; sub.overflowMode = TextOverflowModes.Ellipsis;
                    y += 96f;
                }
                pickerContent.sizeDelta = new Vector2(0, Mathf.Max(pickerScroll.viewport.rect.height, y + 8f));
                pickerScroll.verticalNormalizedPosition = 1f;
                return;
            }

            var photos = session.State.phone.photos
                .Where(p => p != null && (pickerFilter != "evidence" || p.isEvidence))
                .AsEnumerable().Reverse().ToList();

            if (photos.Count == 0)
            {
                string msg = pickerFilter == "evidence"
                    ? "还没有收集到关键物证照片。\n在岛上按 C 打开取景器，对准花材台、旧储物柜、研究所设备或同框岛民按 P 拍摄。"
                    : "相册里还没有照片。\n在岛上随时按 P 拍照，或按 C 打开侦探取景器取证。";
                var empty = Label("No photos", pickerContent, Vector2.up, Vector2.up, new Vector2(12, -18), new Vector2(areaWidth - 24, 100), msg, 15, new Color(.78f, .85f, .94f, .86f));
                empty.richText = false;
                pickerContent.sizeDelta = new Vector2(0, 140);
                return;
            }

            int cols = 2;
            float gap = 10f;
            float cardW = (areaWidth - gap * (cols - 1) - 4f) / cols;
            float cardH = 166f;
            for (int i = 0; i < photos.Count; i++)
            {
                var photo = photos[i];
                int col = i % cols;
                int row = i / cols;
                float x = 2f + col * (cardW + gap);
                float cy = 4f + row * (cardH + gap);

                var card = Panel("Pick " + photo.id, pickerContent, Vector2.up, Vector2.up, new Vector2(x, -cy), new Vector2(cardW, cardH), PickerCardBg, true);
                ((RoundedPanel)card).CornerRadius = 14;
                ((RoundedPanel)card).SetBorder(photo.isEvidence ? new Color(.95f, .78f, .36f, .62f) : new Color(.82f, .88f, 1f, .24f), 1.1f);
                var btn = card.gameObject.AddComponent<Button>();
                btn.targetGraphic = card;
                btn.navigation = new Navigation { mode = Navigation.Mode.None };
                btn.onClick.AddListener(() => SelectPhotoAttachment(photo));

                var thumbRt = Rect("Thumb", card.transform, Vector2.up, Vector2.up, new Vector2(8, -8), new Vector2(cardW - 16, 104));
                var thumbImg = thumbRt.gameObject.AddComponent<Image>();
                thumbImg.color = new Color(.07f, .10f, .16f, .8f);
                thumbImg.raycastTarget = false;
                string thumbPath = PhotoCaptureService.ResolvePath(session.State.phone, photo.thumbnailFileName);
                string fullPath = PhotoCaptureService.ResolvePath(session.State.phone, photo.fileName);
                thumbRt.gameObject.AddComponent<PhotoImageView>().Load(!string.IsNullOrEmpty(thumbPath) ? thumbPath : fullPath);

                if (photo.isEvidence)
                {
                    var pill = Panel("EvPill", card.transform, Vector2.up, Vector2.up, new Vector2(14, -14), new Vector2(68, 22), EvidenceGoldBg, true);
                    ((RoundedPanel)pill).CornerRadius = 11;
                    ((RoundedPanel)pill).SetBorder(EvidenceGold, 0.9f);
                    pill.raycastTarget = false;
                    var pt = Label("EvTxt", pill.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(64, 20), "★ 物证", 11.5f, EvidenceGold, TextAlignmentOptions.Center);
                    pt.richText = false;
                }

                string labelTitle = photo.isEvidence && !string.IsNullOrEmpty(photo.evidenceTitle) ? photo.evidenceTitle : (photo.title ?? "留住这一刻");
                var titleLbl = Label("PhotoTitle", card.transform, Vector2.up, Vector2.up, new Vector2(10, -118), new Vector2(cardW - 20, 22), labelTitle, 14f, Paper);
                titleLbl.richText = false; titleLbl.overflowMode = TextOverflowModes.Ellipsis;

                string placeName = Enum.TryParse<PlaceId>(photo.place, out var pid) ? GameUI.PlaceName(pid) : (photo.place ?? "");
                string metaStr = $"D{photo.day} · {GameClock.PeriodName((TimePeriod)Mathf.Clamp(photo.period, 0, 3))} · {placeName}";
                var metaLbl = Label("PhotoMeta", card.transform, Vector2.up, Vector2.up, new Vector2(10, -141), new Vector2(cardW - 20, 18), metaStr, 11.5f, new Color(.72f, .80f, .90f, .85f));
                metaLbl.richText = false; metaLbl.overflowMode = TextOverflowModes.Ellipsis;
            }

            int totalRows = (photos.Count + cols - 1) / cols;
            float totalH = 4f + totalRows * (cardH + gap);
            pickerContent.sizeDelta = new Vector2(0, Mathf.Max(pickerScroll.viewport.rect.height, totalH + 8f));
            pickerScroll.verticalNormalizedPosition = 1f;
        }

        void UpdateTabStyle(string tabName, bool active)
        {
            var tr = pickerPanel?.Find(tabName);
            if (tr != null && tr.TryGetComponent<Image>(out var img))
                img.color = active ? PickerTabActive : PickerTabIdle;
        }

        public void ShowPlayerPhotoLine(string captionText, PhoneSavedPhoto photo)
        {
            if (photo == null) return;
            ambientBubble?.Clear();
            EndFollowingSpeech(); speechStarted = false; FinishTyping();
            string thumbPath = PhotoCaptureService.ResolvePath(session?.State?.phone, photo.thumbnailFileName);
            string fullPath = PhotoCaptureService.ResolvePath(session?.State?.phone, photo.fileName);
            string displayTitle = photo.isEvidence && !string.IsNullOrEmpty(photo.evidenceTitle)
                ? "★ 出示物证：" + photo.evidenceTitle
                : "出示照片：" + (photo.title ?? "留住这一刻");
            AddPhotoBubble(captionText, fullPath, !string.IsNullOrEmpty(thumbPath) ? thumbPath : fullPath, displayTitle, photo.isEvidence, photo.evidenceSummary);
            lastSpeaker = "player"; revealed = 0; typing = false;
            RefreshHistoryLayout();
        }

        public void ShowPlayerRecordingLine(string captionText, PhoneSavedRecording rec)
        {
            if (rec == null) return;
            ambientBubble?.Clear();
            EndFollowingSpeech(); speechStarted = false; FinishTyping();
            string title = "隔墙录音 · " + (string.IsNullOrEmpty(rec.title) ? "秘密交谈" : rec.title);
            AddRecordingBubble(captionText, title, rec.summary ?? rec.transcript ?? "");
            lastSpeaker = "player"; revealed = 0; typing = false;
            RefreshHistoryLayout();
        }

        void AddPhotoBubble(string caption, string fullPath, string thumbPath, string badgeTitle, bool isEvidence, string summary)
        {
            emptyPrompt.gameObject.SetActive(false);
            var row = Rect("Player photo message", content, Vector2.up, Vector2.up, Vector2.zero, Vector2.zero);
            row.anchorMax = Vector2.one;
            var panel = FinalKitAssets.Bubble("bubble-player", row, Vector2.one, Vector2.one, Vector2.zero, new Vector2(334, 240));
            panel.raycastTarget = true;

            // Real rendered photograph inside the chat bubble
            var frameRt = Rect("Bubble photo frame", panel.transform, Vector2.up, Vector2.up, new Vector2(22, -20), new Vector2(268, 150));
            var frameBg = frameRt.gameObject.AddComponent<RoundedPanel>();
            frameBg.CornerRadius = 12;
            frameBg.color = new Color(.06f, .09f, .15f, .92f);
            frameBg.SetBorder(isEvidence ? EvidenceGold : new Color(1, 1, 1, .35f), isEvidence ? 1.5f : 1f);
            frameBg.raycastTarget = true;

            var picRt = Stretch("Bubble photo img", frameRt, new Vector2(3, 3), new Vector2(-3, -3));
            var picImg = picRt.gameObject.AddComponent<Image>();
            picImg.color = Color.white;
            picImg.raycastTarget = false;
            picRt.gameObject.AddComponent<PhotoImageView>().Load(thumbPath);

            var openFull = frameRt.gameObject.AddComponent<Button>();
            openFull.targetGraphic = frameBg;
            openFull.navigation = new Navigation { mode = Navigation.Mode.None };
            openFull.onClick.AddListener(() => ShowDialogueLightbox(fullPath, badgeTitle, summary));

            var tagLbl = Label("Photo badge", panel.transform, Vector2.up, Vector2.up, new Vector2(24, -176), new Vector2(264, 22), badgeTitle, 14f, isEvidence ? new Color(.55f, .36f, .05f, 1f) : new Color(.22f, .28f, .40f, .9f));
            tagLbl.richText = false;
            tagLbl.overflowMode = TextOverflowModes.Ellipsis;

            string bodyText = string.IsNullOrWhiteSpace(caption) ? "（递出这张照片让对方看）" : caption;
            var text = Label("Message", panel.transform, Vector2.up, Vector2.up, new Vector2(24, -202), new Vector2(264, 32), bodyText, 21, BubbleInk);
            text.richText = false; text.lineSpacing = 4; text.maxVisibleCharacters = int.MaxValue;

            var bubble = new ChatBubble
            {
                Row = row,
                Panel = panel.rectTransform,
                Text = text,
                Surface = panel,
                IsPlayer = true,
                MediaHeight = 186f,
                MinBubbleWidth = 312f
            };
            ApplyBubblePalette(bubble);
            history.Add(bubble);
            historyText = text;
            if (history.Count > 12) { Destroy(history[0].Row.gameObject); history.RemoveAt(0); }
        }

        void AddRecordingBubble(string caption, string title, string excerpt)
        {
            emptyPrompt.gameObject.SetActive(false);
            var row = Rect("Player recording message", content, Vector2.up, Vector2.up, Vector2.zero, Vector2.zero);
            row.anchorMax = Vector2.one;
            var panel = FinalKitAssets.Bubble("bubble-player", row, Vector2.one, Vector2.one, Vector2.zero, new Vector2(334, 150));
            panel.raycastTarget = true;

            var cardRt = Rect("Recording card", panel.transform, Vector2.up, Vector2.up, new Vector2(22, -20), new Vector2(276, 68));
            var cardBg = cardRt.gameObject.AddComponent<RoundedPanel>();
            cardBg.CornerRadius = 12;
            cardBg.color = new Color(.06f, .12f, .18f, .92f);
            cardBg.SetBorder(AcousticTeal, 1.2f);
            cardBg.raycastTarget = false;

            var wave = FinalKitAssets.Icon("waveform", cardRt, new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(12, 0), new Vector2(20, 24));
            wave.color = AcousticTeal;
            var rTitle = Label("RecTitle", cardRt, Vector2.up, Vector2.up, new Vector2(40, -8), new Vector2(226, 20), title, 13.5f, AcousticTeal);
            rTitle.richText = false; rTitle.overflowMode = TextOverflowModes.Ellipsis;
            var rSub = Label("RecSub", cardRt, Vector2.up, Vector2.up, new Vector2(40, -30), new Vector2(226, 30), excerpt, 12f, new Color(.84f, .90f, .96f, .88f));
            rSub.richText = false; rSub.overflowMode = TextOverflowModes.Ellipsis;

            string bodyText = string.IsNullOrWhiteSpace(caption) ? "（向对方提及隔墙听见的这段话）" : caption;
            var text = Label("Message", panel.transform, Vector2.up, Vector2.up, new Vector2(24, -96), new Vector2(272, 32), bodyText, 21, BubbleInk);
            text.richText = false; text.lineSpacing = 4; text.maxVisibleCharacters = int.MaxValue;

            var bubble = new ChatBubble
            {
                Row = row,
                Panel = panel.rectTransform,
                Text = text,
                Surface = panel,
                IsPlayer = true,
                MediaHeight = 80f,
                MinBubbleWidth = 320f
            };
            ApplyBubblePalette(bubble);
            history.Add(bubble);
            historyText = text;
            if (history.Count > 12) { Destroy(history[0].Row.gameObject); history.RemoveAt(0); }
        }

        void ShowDialogueLightbox(string photoPath, string title, string summary)
        {
            CloseDialogueLightbox();
            if (root == null) return;
            var view = Stretch("Dialogue photo lightbox", root, Vector2.zero, Vector2.zero);
            dialogueLightbox = view.gameObject;
            var cover = view.gameObject.AddComponent<Image>();
            cover.color = new Color(.02f, .04f, .07f, .95f);
            cover.raycastTarget = true;

            var imgRt = Stretch("Full photo", view, new Vector2(90, 140), new Vector2(-90, -100));
            imgRt.pivot = Vector2.one * .5f;
            var img = imgRt.gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            if (!imgRt.gameObject.AddComponent<PhotoImageView>().Load(photoPath))
            {
                img.color = Color.clear;
                Label("Missing", view, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(600, 48), "照片文件暂时无法读取", 22, Paper, TextAlignmentOptions.Center);
            }

            var head = Label("Lightbox Title", view, new Vector2(.5f, 1), new Vector2(.5f, 1), new Vector2(0, -34), new Vector2(1000, 38), title ?? "", 24, EvidenceGold, TextAlignmentOptions.Center);
            head.richText = false;

            if (!string.IsNullOrEmpty(summary))
            {
                var sub = Label("Lightbox Summary", view, new Vector2(.5f, 0), new Vector2(.5f, 0), new Vector2(0, 74), new Vector2(1100, 56), summary, 17, Paper, TextAlignmentOptions.Center);
                sub.richText = false;
            }

            var closeBtn = Button("Close lightbox", view, Vector2.up, Vector2.up, new Vector2(36, -28), new Vector2(140, 42), "‹ 返回交谈", CloseDialogueLightbox, false, 16);
            ((RectTransform)closeBtn.transform).pivot = Vector2.up;

            var hint = Label("Lightbox Hint", view, new Vector2(.5f, 0), new Vector2(.5f, 0), new Vector2(0, 24), new Vector2(600, 26), "按 Esc 返回当前交谈", 15, new Color(.78f, .86f, .95f, .8f), TextAlignmentOptions.Center);
            hint.richText = false;
        }

        public void CloseDialogueLightbox()
        {
            if (dialogueLightbox != null)
            {
                Destroy(dialogueLightbox);
                dialogueLightbox = null;
            }
        }

        void ResetPhotoControls()
        {
            CloseDialogueLightbox();
            SetPhotoPickerOpen(false);
            ClearPendingAttachment();
        }
    }
}
