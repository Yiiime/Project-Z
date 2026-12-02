using System;
using System.Collections;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Seabreeze
{
    /// <summary>Captures the actual displayed frame, binds real in-frame physical evidence, and stores Polaroid thumbnails.</summary>
    public sealed class PhotoCaptureService : MonoBehaviour
    {
        public static PhotoCaptureService Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Instance = null; }

        GameSession session;
        CameraViewfinderOverlay viewfinder;
        bool capturing;
        float nextCapture;
        public bool IsCapturing => capturing;
        public bool ViewfinderOpen => viewfinder != null && viewfinder.IsOpen;
        public event Action<PhoneSavedPhoto> PhotoCaptured;

        public void Initialize(GameSession owner)
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            session = owner;
            viewfinder = gameObject.AddComponent<CameraViewfinderOverlay>();
            viewfinder.Initialize(owner, this);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void ToggleViewfinder() => SetViewfinderOpen(!ViewfinderOpen);

        public void SetViewfinderOpen(bool open)
        {
            viewfinder?.SetOpen(open);
        }

        void Update()
        {
            if (TypingInField()) return;
            if (GameInput.Pressed(Key.C) && session != null && !session.IsAtTitle && !session.InputBlocked && !(GameUI.Instance?.HasOverlay ?? false) && !NativeLiveHost.IsActive)
            {
                ToggleViewfinder();
                return;
            }
            if (ViewfinderOpen)
            {
                if (GameInput.Pressed(Key.Escape)) { SetViewfinderOpen(false); return; }
                if (GameInput.Pressed(Key.Space) || GameInput.Pressed(Key.P)) { Capture(); return; }
            }
            else if (GameInput.Pressed(Key.P))
            {
                Capture();
            }
        }

        static bool TypingInField()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected != null)
            {
                var text = selected.GetComponentInParent<TMP_InputField>();
                if (text != null && text.isFocused) return true;
                var legacy = selected.GetComponentInParent<InputField>();
                if (legacy != null && legacy.isFocused) return true;
            }
            // The native live room uses UI Toolkit rather than an EventSystem input field.
            // Inspect documents only on the hotkey press, never as a per-frame scene search.
            foreach (var document in FindObjectsByType<UnityEngine.UIElements.UIDocument>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var focused = document.rootVisualElement?.focusController?.focusedElement as UnityEngine.UIElements.VisualElement;
                for (var element = focused; element != null; element = element.parent)
                    if (element is UnityEngine.UIElements.TextField) return true;
            }
            return false;
        }

        public bool Capture()
        {
            if (session == null || session.State == null || session.IsAtTitle || capturing || Time.unscaledTime < nextCapture)
                return false;
            capturing = true;
            nextCapture = Time.unscaledTime + .8f;
            StartCoroutine(CaptureFrame(session.State));
            return true;
        }

        IEnumerator CaptureFrame(SaveData owner)
        {
            // Evaluate real visible physical targets BEFORE hiding viewfinder & snapping frame.
            bool inWorldView = session != null && !session.IsAtTitle && !session.InputBlocked &&
                !(GameUI.Instance?.HasOverlay ?? false) && !NativeLiveHost.IsActive;
            var evidence = inWorldView ? EvidenceCatalog.EvaluateShutter(session, WorldDirector.Instance) : new FrameCaptureEvidence
            {
                SuggestedPhotoTitle = GameUI.PlaceName(session.CurrentPlace) + " · 留住这一刻",
                EvidenceSummary = "按下快门时，眼前的画面。"
            };
            bool isNewHighImpact = evidence.IsEvidence && !EvidenceCatalog.HasCollected(owner.phone, evidence.EvidenceId);

            // Hide viewfinder chrome during the exact screenshot frame so the saved PNG is pure.
            viewfinder?.SetHiddenForShutter(true);
            yield return new WaitForEndOfFrame();
            Texture2D frame = null;
            Texture2D thumbnail = null;
            string path = null, thumbPath = null;
            bool recorded = false;
            PhoneSavedPhoto savedPhoto = null;
            try
            {
                if (session == null || session.State != owner || session.IsAtTitle) yield break;
                if (owner.phone == null) owner.phone = new PhoneSaveState();
                owner.phone.Sanitize();
                if (!Guid.TryParseExact(owner.phone.albumId, "N", out _)) owner.phone.albumId = Guid.NewGuid().ToString("N");
                string id = "photo_" + Guid.NewGuid().ToString("N");
                string name = id + ".png", thumbName = id + "_thumb.png";
                path = ResolvePath(owner.phone, name);
                thumbPath = ResolvePath(owner.phone, thumbName);
                frame = ScreenCapture.CaptureScreenshotAsTexture();
                if (frame == null || frame.width < 1 || frame.height < 1) throw new IOException("The game frame is not ready.");
                thumbnail = MakeThumbnail(frame);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                WriteAtomically(path, frame.EncodeToPNG());
                WriteAtomically(thumbPath, thumbnail.EncodeToPNG());
                savedPhoto = new PhoneSavedPhoto
                {
                    id = id, fileName = name, thumbnailFileName = thumbName,
                    title = string.IsNullOrEmpty(evidence.SuggestedPhotoTitle) ? (GameUI.PlaceName(session.CurrentPlace) + " · 留住这一刻") : evidence.SuggestedPhotoTitle,
                    place = owner.place, day = owner.day, period = owner.period,
                    capturedUtc = DateTime.UtcNow.ToString("o"), width = frame.width, height = frame.height,
                    isEvidence = evidence.IsEvidence,
                    evidenceId = evidence.EvidenceId ?? "",
                    evidenceTitle = evidence.EvidenceTitle ?? "",
                    evidenceSummary = evidence.EvidenceSummary ?? "",
                    spotId = evidence.SpotId ?? "",
                    capturedActorIds = evidence.CapturedActorIds ?? Array.Empty<string>(),
                    presentedToActors = Array.Empty<string>()
                };
                owner.phone.photos.Add(savedPhoto);
                recorded = true;
                bool saved = session.Save();
                session.NotifyChanged();
                AmbientAudio.Instance?.PlayCameraShutter(evidence.IsEvidence);
                if (isNewHighImpact)
                {
                    var def = EvidenceCatalog.FindById(evidence.EvidenceId);
                    if (def == null || def.HighImpact)
                        WorldTensionDirector.Instance?.TriggerAnomalyPulse(0.28f, AnomalyPulseKind.SensitiveTopic, "EVIDENCE  //  CAPTURED");
                }
                string toast = evidence.IsEvidence
                    ? $"★ 已取证「{evidence.EvidenceTitle}」· 对话时点相册图标可直接出示给岛民"
                    : (saved ? "咔嚓。照片已放进手机相册。" : "照片已拍下；存档暂未写入，请稍后手动保存。");
                session.Story?.Notify(toast);
            }
            catch (Exception exception)
            {
                if (!recorded) { TryDelete(path); TryDelete(thumbPath); }
                Debug.LogWarning("Photo capture failed: " + exception.Message);
                session?.Story?.Notify("这张照片暂时没能保存，请稍后再试。");
            }
            finally
            {
                viewfinder?.SetHiddenForShutter(false);
                if (frame != null) Destroy(frame);
                if (thumbnail != null) Destroy(thumbnail);
                capturing = false;
            }
            if (recorded && savedPhoto != null)
            {
                viewfinder?.ShowCaptureFeedback(savedPhoto, thumbPath);
                PhotoCaptured?.Invoke(savedPhoto);
            }
        }

        public static string ResolvePath(PhoneSaveState phone, string fileName)
        {
            if (phone == null || !Guid.TryParseExact(phone.albumId, "N", out _) || string.IsNullOrEmpty(fileName)
                || fileName != Path.GetFileName(fileName) || fileName.Contains("/") || fileName.Contains("\\")
                || !fileName.StartsWith("photo_", StringComparison.Ordinal) || !fileName.EndsWith(".png", StringComparison.Ordinal)) return "";
            return Path.Combine(Path.GetDirectoryName(SaveRepository.PathOnDisk), "Photos", phone.albumId, fileName);
        }

        static Texture2D MakeThumbnail(Texture source)
        {
            int width = Mathf.Min(512, source.width);
            int height = Mathf.Max(1, Mathf.RoundToInt(source.height * (width / (float)source.width)));
            // ScreenCapture's texture already contains display-ready pixels. A default
            // sRGB render target in a Linear project would encode those values a second
            // time, making only the resized thumbnail look washed out.
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            bool previousSrgbWrite = GL.sRGBWrite;
            try
            {
                GL.sRGBWrite = false;
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                var result = new Texture2D(width, height, TextureFormat.RGB24, false);
                result.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                result.Apply(false, false);
                return result;
            }
            finally { GL.sRGBWrite = previousSrgbWrite; RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target); }
        }

        static void WriteAtomically(string path, byte[] bytes)
        {
            string temporary = path + ".tmp";
            try { File.WriteAllBytes(temporary, bytes); File.Move(temporary, path); }
            finally { TryDelete(temporary); }
        }
        static void TryDelete(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        void OnDisable() { StopAllCoroutines(); capturing = false; }
    }
}
